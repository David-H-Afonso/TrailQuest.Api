using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TrailQuest.Api.Contracts;
using TrailQuest.Api.Infrastructure.Persistence;

namespace TrailQuest.Api.Tests;

public sealed class HouseholdConnectionTests
{
    private const string Callback = "https://household.example/api/integrations/callback/trailquest";
    private const string Base = "/api/integrations/household/v1";
    private const string Verifier = "fixture-verifier-fixture-verifier-fixture-verifier";
    private static readonly string[] AllScopes = ["profile.read", "steps.read", "journey.read"];

    private static object Consent(string[]? scopes = null, bool approved = true, string redirect = Callback, string? challenge = null) => new
    {
        clientId = "household", redirectUri = redirect, state = "fixture-state-value", codeChallengeMethod = "S256",
        codeChallenge = challenge ?? WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier))),
        scopes = scopes ?? AllScopes, approved
    };

    private static async Task<string> CodeAsync(HttpClient person, string[]? scopes = null)
    {
        var response = await person.PostAsJsonAsync($"{Base}/authorize", Consent(scopes));
        response.EnsureSuccessStatusCode();
        var url = new Uri((await response.Content.ReadFromJsonAsync<HouseholdAuthorizeDto>())!.RedirectUrl);
        var query = QueryHelpers.ParseQuery(url.Query);
        Assert.Equal("fixture-state-value", query["state"]); Assert.StartsWith(Callback, url.ToString());
        return query["code"]!;
    }

    private static Task<HttpResponseMessage> RedeemAsync(HttpClient server, string code, string verifier = Verifier, string redirect = Callback) =>
        server.PostAsJsonAsync($"{Base}/token", new { grantType = "authorization_code", clientId = "household", redirectUri = redirect, code, codeVerifier = verifier, persistentRefreshGrant = true });
    private static Task<HttpResponseMessage> RenewAsync(HttpClient server, string token) =>
        server.PostAsJsonAsync($"{Base}/token", new { grantType = "refresh_token", clientId = "household", refreshToken = token, persistentRefreshGrant = true });

    private static async Task<HouseholdTokenDto> LinkAsync(HttpClient person, HttpClient server, string[]? scopes = null)
    {
        var response = await RedeemAsync(server, await CodeAsync(person, scopes));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<HouseholdTokenDto>())!;
    }

    private static async Task<HttpResponseMessage> ReadAsync(HttpClient server, string path, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Base}/{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await server.SendAsync(request);
    }

    // Household is a server: it never sends the web client header.
    private static (WebApplicationFactory<Program> App, HttpClient Server) Start(LocalAppFactory factory)
    {
        var app = factory.WithWebHostBuilder(builder => builder.UseSetting("Household:RedirectUris", $"https://other.example/callback, {Callback}"));
        return (app, app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://127.0.0.1:5187"), AllowAutoRedirect = false }));
    }

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> app, string username, HttpClient? owner = null)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://127.0.0.1:5187"), AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-TrailQuest-Client", "local-web");
        var account = new { username, displayName = $"Name {username}", password = LocalAppFactory.FixturePassword };
        (await (owner ?? client).PostAsJsonAsync(owner is null ? "/api/v1/auth/setup" : "/api/v1/auth/users", account)).EnsureSuccessStatusCode();
        if (owner is not null) (await client.PostAsJsonAsync("/api/v1/auth/login", new { username, password = LocalAppFactory.FixturePassword })).EnsureSuccessStatusCode();
        return client;
    }

    [Fact]
    public async Task Each_person_links_their_own_account_and_shares_only_steps_and_journey()
    {
        using var factory = new LocalAppFactory(); var (app, server) = Start(factory);
        using var owner = await SignInAsync(app, "owner"); using var member = await SignInAsync(app, "member", owner);
        (await owner.PutAsJsonAsync("/api/v1/profiles/personal/days/2026-11-09", new { steps = 4321 })).EnsureSuccessStatusCode();
        (await owner.PostAsJsonAsync("/api/v1/profiles/personal/journeys", new { routeId = "tokyo", startedOn = "2026-11-09" })).EnsureSuccessStatusCode();

        var mine = await LinkAsync(owner, server); var theirs = await LinkAsync(member, server);
        Assert.Equal("Name owner", mine.Account.DisplayName); Assert.NotEqual(mine.Account.Id, theirs.Account.Id);
        Assert.True(mine.PersistentRefreshGrant); Assert.Equal(900, mine.ExpiresIn);
        var me = await (await ReadAsync(server, "me", mine.AccessToken)).Content.ReadFromJsonAsync<HouseholdMeDto>();
        Assert.Equal(mine.ConnectionId, me!.ConnectionId); Assert.Equal(AllScopes, me.Scopes);

        var summary = (await (await ReadAsync(server, "summary", mine.AccessToken)).Content.ReadFromJsonAsync<HouseholdSummaryDto>())!;
        Assert.Equal(4321, summary.Steps!.Today); Assert.NotNull(summary.Journey); Assert.NotNull(summary.Journey.NextCheckpoint);
        var json = await (await ReadAsync(server, "summary", mine.AccessToken)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["date", "steps", "journey"], json.EnumerateObject().Select(x => x.Name));
        var other = (await (await ReadAsync(server, "summary", theirs.AccessToken)).Content.ReadFromJsonAsync<HouseholdSummaryDto>())!;
        Assert.Equal(0, other.Steps!.Today); Assert.Equal(0, other.Journey!.DistanceKm);

        // The Household credential opens nothing else.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/profiles/personal/health");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", mine.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await server.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Consent_needs_a_session_the_web_header_and_a_registered_address()
    {
        using var factory = new LocalAppFactory(); var (app, server) = Start(factory); using var owner = await SignInAsync(app, "owner");
        Assert.Equal(HttpStatusCode.Forbidden, (await server.PostAsJsonAsync($"{Base}/authorize", Consent())).StatusCode);
        using var anonymous = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://127.0.0.1:5187") });
        anonymous.DefaultRequestHeaders.Add("X-TrailQuest-Client", "local-web");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync($"{Base}/authorize", Consent())).StatusCode);
        foreach (var request in new[] { Consent(redirect: Callback + "/"), Consent(redirect: "https://evil.example"), Consent(["profile.read", "wellness:read"]), Consent([]), Consent(challenge: "short") })
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync($"{Base}/authorize", request)).StatusCode);
        var denied = await (await owner.PostAsJsonAsync($"{Base}/authorize", Consent(approved: false))).Content.ReadFromJsonAsync<HouseholdAuthorizeDto>();
        Assert.Contains("error=access_denied", denied!.RedirectUrl); Assert.DoesNotContain("code=", denied.RedirectUrl);
        Assert.Empty((await owner.GetFromJsonAsync<HouseholdLinkDto[]>("/api/v1/integrations/household"))!);
    }

    [Fact]
    public async Task A_code_works_once_and_only_with_its_verifier_address_and_time()
    {
        using var factory = new LocalAppFactory(); var (app, server) = Start(factory); using var owner = await SignInAsync(app, "owner");
        var used = await CodeAsync(owner);
        (await RedeemAsync(server, used)).EnsureSuccessStatusCode();
        await AssertInvalidGrant(await RedeemAsync(server, used));
        var wrong = await CodeAsync(owner);
        await AssertInvalidGrant(await RedeemAsync(server, wrong, new string('x', 50)));
        await AssertInvalidGrant(await RedeemAsync(server, wrong));
        await AssertInvalidGrant(await RedeemAsync(server, await CodeAsync(owner), redirect: "https://other.example/callback"));
        var late = await CodeAsync(owner); factory.Clock.Now = factory.Clock.Now.AddMinutes(6);
        await AssertInvalidGrant(await RedeemAsync(server, late));
        Assert.Single((await owner.GetFromJsonAsync<HouseholdLinkDto[]>("/api/v1/integrations/household"))!);
    }

    [Fact]
    public async Task Access_expires_the_grant_lasts_and_either_side_can_end_it()
    {
        using var factory = new LocalAppFactory(); var (app, server) = Start(factory);
        using var owner = await SignInAsync(app, "owner"); using var member = await SignInAsync(app, "member", owner);
        var link = await LinkAsync(owner, server);
        factory.Clock.Now = factory.Clock.Now.AddDays(200);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ReadAsync(server, "me", link.AccessToken)).StatusCode);
        var renewed = (await (await RenewAsync(server, link.RefreshToken)).Content.ReadFromJsonAsync<HouseholdTokenDto>())!;
        Assert.Equal(link.RefreshToken, renewed.RefreshToken); Assert.Equal(link.ConnectionId, renewed.ConnectionId);
        Assert.Equal(HttpStatusCode.OK, (await ReadAsync(server, "me", renewed.AccessToken)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await member.DeleteAsync($"/api/v1/integrations/household/{link.ConnectionId}")).StatusCode);
        (await owner.DeleteAsync($"/api/v1/integrations/household/{link.ConnectionId}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await ReadAsync(server, "me", renewed.AccessToken)).StatusCode);
        await AssertInvalidGrant(await RenewAsync(server, link.RefreshToken));

        var second = await LinkAsync(member, server);
        Assert.Equal(HttpStatusCode.NoContent, (await server.PostAsJsonAsync($"{Base}/revoke", new { token = second.RefreshToken, tokenTypeHint = "refresh_token" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await server.PostAsJsonAsync($"{Base}/revoke", new { token = second.RefreshToken })).StatusCode);
        await AssertInvalidGrant(await RenewAsync(server, second.RefreshToken));
    }

    [Fact]
    public async Task Missing_scopes_hide_their_data_and_only_hashes_are_stored()
    {
        using var factory = new LocalAppFactory(); var (app, server) = Start(factory); using var owner = await SignInAsync(app, "owner");
        var journeyOnly = await LinkAsync(owner, server, ["journey.read"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await ReadAsync(server, "me", journeyOnly.AccessToken)).StatusCode);
        Assert.Null((await (await ReadAsync(server, "summary", journeyOnly.AccessToken)).Content.ReadFromJsonAsync<HouseholdSummaryDto>())!.Steps);
        var profileOnly = await LinkAsync(owner, server, ["profile.read"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await ReadAsync(server, "summary", profileOnly.AccessToken)).StatusCode);
        await using var scope = app.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<TrailQuestDbContext>();
        var refresh = await db.HouseholdLinks.Select(x => x.RefreshTokenHash).ToListAsync(); var access = await db.HouseholdAccessTokens.Select(x => x.TokenHash).ToListAsync();
        Assert.DoesNotContain(journeyOnly.RefreshToken, refresh); Assert.DoesNotContain(journeyOnly.AccessToken, access);
        Assert.All(refresh.Concat(access), x => Assert.Equal(64, x!.Length));
    }

    private static async Task AssertInvalidGrant(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_grant", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }
}
