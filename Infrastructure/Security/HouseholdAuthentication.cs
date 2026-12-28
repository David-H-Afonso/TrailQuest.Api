using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TrailQuest.Api.Infrastructure.Persistence;

namespace TrailQuest.Api.Infrastructure.Security;

public sealed class HouseholdAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
    UrlEncoder encoder, TrailQuestDbContext db, TimeProvider clock) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "household";
    public const string LinkClaim = "household_link";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var authorization = Request.Headers.Authorization.ToString();
        if (!authorization.StartsWith("Bearer ", StringComparison.Ordinal)) return AuthenticateResult.NoResult();
        if (authorization.Length > 107) return AuthenticateResult.Fail("Invalid Household credential.");
        var hash = IntegrationAuthentication.Hash(authorization[7..]);
        var found = await db.HouseholdAccessTokens.AsNoTracking().Where(x => x.TokenHash == hash)
            .Join(db.HouseholdLinks, x => x.LinkId, x => x.Id, (token, link) => new { token.ExpiresAtUtc, link.Id, link.UserId, link.Scopes })
            .SingleOrDefaultAsync(Context.RequestAborted);
        if (found is null || found.ExpiresAtUtc <= clock.GetUtcNow()) return AuthenticateResult.Fail("Invalid Household credential.");
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, found.UserId), new(LinkClaim, found.Id) };
        claims.AddRange(found.Scopes.Split(' ').Select(x => new Claim("scope", x)));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = 401;
        return Response.WriteAsJsonAsync(new { code = "integration_authentication_required", title = "A valid Household connection is required.", status = 401 });
    }
}
