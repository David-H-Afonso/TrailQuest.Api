using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using TrailQuest.Api.Contracts;
using TrailQuest.Api.Domain.Entities;
using TrailQuest.Api.Infrastructure.Catalog;
using TrailQuest.Api.Infrastructure.Persistence;
using TrailQuest.Api.Infrastructure.Security;

namespace TrailQuest.Api.Application;

/// <summary>Household connection protocol v1: one-time code with PKCE, short access tokens and a revocable refresh grant.</summary>
public sealed partial class HouseholdService(TrailQuestDbContext db, CurrentUser current, AdventureService adventure, RouteCatalog catalog,
    IConfiguration configuration, TimeProvider clock)
{
    public const string ProfileRead = "profile.read", StepsRead = "steps.read", JourneyRead = "journey.read";
    public static readonly string[] Scopes = [ProfileRead, StepsRead, JourneyRead];
    private const string ClientId = "household";
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5), AccessLifetime = TimeSpan.FromMinutes(15);

    public async Task<HouseholdAuthorizeDto> AuthorizeAsync(HouseholdAuthorizeRequest request, CancellationToken ct)
    {
        if (request.ClientId != ClientId || !IsRegistered(request.RedirectUri))
            throw new AppException("invalid_redirect_uri", 400, "This Household address is not registered in TrailQuest.");
        if (request.State.Length is < 16 or > 512 || request.CodeChallengeMethod != "S256" || !Challenge().IsMatch(request.CodeChallenge) ||
            request.Scopes.Count == 0 || request.Scopes.Any(x => !Scopes.Contains(x)))
            throw new AppException("invalid_household_request", 400, "The connection request is not valid.");
        if (!request.Approved) return new(Redirect(request, "error", "access_denied"));

        var userId = current.Id;
        var now = clock.GetUtcNow();
        var waiting = await db.HouseholdLinks.Where(x => x.UserId == userId && x.RefreshTokenHash == null).ToListAsync(ct);
        db.HouseholdLinks.RemoveRange(waiting.Where(x => x.CodeExpiresAtUtc <= now));
        var code = NewCredential();
        db.HouseholdLinks.Add(new HouseholdLink
        {
            UserId = userId, Scopes = string.Join(' ', Scopes.Where(request.Scopes.Contains)), CreatedAtUtc = now,
            CodeHash = IntegrationAuthentication.Hash(code), CodeChallenge = request.CodeChallenge, RedirectUri = request.RedirectUri,
            CodeExpiresAtUtc = now + CodeLifetime
        });
        await db.SaveChangesAsync(ct);
        return new(Redirect(request, "code", code));
    }

    public Task<HouseholdTokenDto> ExchangeAsync(HouseholdTokenRequest request, CancellationToken ct) => request switch
    {
        { ClientId: not ClientId } => throw new AppException("invalid_client", 400, "Unknown application."),
        { GrantType: "authorization_code", Code: { Length: <= 100 } code, CodeVerifier: { } verifier, RedirectUri: { } uri } => RedeemAsync(code, verifier, uri, ct),
        { GrantType: "refresh_token", RefreshToken: { Length: <= 100 } token } => RenewAsync(token, ct),
        _ => throw InvalidGrant()
    };

    public async Task RevokeAsync(string token, CancellationToken ct)
    {
        if (token.Length > 100) return;
        var hash = IntegrationAuthentication.Hash(token);
        await db.HouseholdLinks.Where(x => x.RefreshTokenHash == hash ||
            db.HouseholdAccessTokens.Any(y => y.TokenHash == hash && y.LinkId == x.Id)).ExecuteDeleteAsync(ct);
    }

    public async Task<HouseholdMeDto> MeAsync(string linkId, CancellationToken ct)
    {
        var link = await db.HouseholdLinks.AsNoTracking().SingleAsync(x => x.Id == linkId, ct);
        return new(link.Id, await AccountAsync(link.UserId, ct), link.Scopes.Split(' '));
    }

    public async Task<HouseholdSummaryDto> SummaryAsync(bool steps, bool journey, CancellationToken ct)
    {
        var dashboard = await adventure.GetDashboardAsync("personal", ct);
        var active = journey ? dashboard.CurrentJourney : null;
        var route = active is null ? null : active.Definition ?? catalog.Routes.FirstOrDefault(x => x.Id == active.RouteId);
        return new(dashboard.Today,
            steps ? new(dashboard.TodayActivity.Steps, dashboard.Settings.DailyStepGoal, dashboard.TodayActivity.DistanceKm) : null,
            active is null || route is null ? null : new(route.Name, route.Region, active.DistanceKm, route.DistanceKm, active.ProgressPercent,
                route.Checkpoints.FirstOrDefault(x => x.Id == active.NextCheckpointId)?.Name, active.NextCheckpointRemainingKm));
    }

    public async Task<IReadOnlyList<HouseholdLinkDto>> LinksAsync(CancellationToken ct)
    {
        var userId = current.Id;
        var links = await db.HouseholdLinks.AsNoTracking().Where(x => x.UserId == userId && x.RefreshTokenHash != null).ToListAsync(ct);
        return links.OrderByDescending(x => x.CreatedAtUtc).Select(x => new HouseholdLinkDto(x.Id, x.Scopes.Split(' '), x.CreatedAtUtc, x.LastUsedAtUtc)).ToList();
    }

    public async Task<bool> UnlinkAsync(string id, CancellationToken ct)
    {
        var userId = current.Id;
        return await db.HouseholdLinks.Where(x => x.Id == id && x.UserId == userId).ExecuteDeleteAsync(ct) == 1;
    }

    private async Task<HouseholdTokenDto> RedeemAsync(string code, string verifier, string redirectUri, CancellationToken ct)
    {
        var hash = IntegrationAuthentication.Hash(code);
        var link = await db.HouseholdLinks.AsNoTracking().SingleOrDefaultAsync(x => x.CodeHash == hash, ct) ?? throw InvalidGrant();
        // A code works once, whether or not the rest of the request is right.
        if (await db.HouseholdLinks.Where(x => x.Id == link.Id && x.CodeHash == hash)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.CodeHash, (string?)null), ct) != 1) throw InvalidGrant();
        if (link.CodeExpiresAtUtc <= clock.GetUtcNow() || link.RedirectUri != redirectUri || !Verifier().IsMatch(verifier) ||
            WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))) != link.CodeChallenge)
        {
            await db.HouseholdLinks.Where(x => x.Id == link.Id).ExecuteDeleteAsync(ct);
            throw InvalidGrant();
        }
        return await IssueAsync(link, NewCredential(), ct);
    }

    private async Task<HouseholdTokenDto> RenewAsync(string refreshToken, CancellationToken ct)
    {
        var hash = IntegrationAuthentication.Hash(refreshToken);
        var link = await db.HouseholdLinks.AsNoTracking().SingleOrDefaultAsync(x => x.RefreshTokenHash == hash, ct) ?? throw InvalidGrant();
        return await IssueAsync(link, refreshToken, ct);
    }

    private async Task<HouseholdTokenDto> IssueAsync(HouseholdLink link, string refreshToken, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hash = IntegrationAuthentication.Hash(refreshToken);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // The person may have removed the link while this request was running.
        if (await db.HouseholdLinks.Where(x => x.Id == link.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.RefreshTokenHash, hash)
                .SetProperty(y => y.LastUsedAtUtc, now).SetProperty(y => y.CodeChallenge, (string?)null)
                .SetProperty(y => y.RedirectUri, (string?)null).SetProperty(y => y.CodeExpiresAtUtc, (DateTimeOffset?)null), ct) != 1) throw InvalidGrant();
        var previous = await db.HouseholdAccessTokens.Where(x => x.LinkId == link.Id).ToListAsync(ct);
        db.HouseholdAccessTokens.RemoveRange(previous.Where(x => x.ExpiresAtUtc <= now));
        var access = NewCredential();
        db.HouseholdAccessTokens.Add(new HouseholdAccessToken { TokenHash = IntegrationAuthentication.Hash(access), LinkId = link.Id, ExpiresAtUtc = now + AccessLifetime });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        // The grant lasts until it is revoked; the seconds are only for clients that require a number.
        return new("Bearer", access, (int)AccessLifetime.TotalSeconds, refreshToken, (int)TimeSpan.FromDays(30).TotalSeconds,
            link.Scopes, link.Id, await AccountAsync(link.UserId, ct), true);
    }

    private async Task<HouseholdAccountDto> AccountAsync(string userId, CancellationToken ct) =>
        new($"trailquest_{userId}", await db.Users.Where(x => x.Id == userId).Select(x => x.DisplayName).SingleAsync(ct));

    private bool IsRegistered(string uri) => (configuration["Household:RedirectUris"] ?? "")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(uri, StringComparer.Ordinal);

    private static string Redirect(HouseholdAuthorizeRequest request, string key, string value) =>
        QueryHelpers.AddQueryString(request.RedirectUri, new Dictionary<string, string?> { ["state"] = request.State, [key] = value });

    private static string NewCredential() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    private static AppException InvalidGrant() => new("invalid_grant", 400, "The Household connection is no longer valid.");

    [GeneratedRegex("^[A-Za-z0-9_-]{43}$")] private static partial Regex Challenge();
    [GeneratedRegex("^[A-Za-z0-9._~-]{43,128}$")] private static partial Regex Verifier();
}
