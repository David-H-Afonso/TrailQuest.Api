using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TrailQuest.Api.Application;
using TrailQuest.Api.Contracts;
using TrailQuest.Api.Infrastructure.Security;

namespace TrailQuest.Api.Controllers;

[ApiController, Route(BasePath), EnableRateLimiting("household")]
public sealed class HouseholdController(HouseholdService household) : ControllerBase
{
    public const string BasePath = "api/integrations/household/v1";
    // Called by the Household server with its own credential and no browser session, so the web client header does not apply.
    public static bool IsServerCall(PathString path) => path == $"/{BasePath}/token" || path == $"/{BasePath}/revoke";

    [HttpPost("authorize"), Authorize]
    public Task<HouseholdAuthorizeDto> Approve(HouseholdAuthorizeRequest request, CancellationToken ct) => household.AuthorizeAsync(request, ct);

    [HttpPost("token")]
    public Task<HouseholdTokenDto> Token(HouseholdTokenRequest request, CancellationToken ct) => household.ExchangeAsync(request, ct);

    [HttpPost("revoke")]
    public async Task<IActionResult> Revoke(HouseholdRevokeRequest request, CancellationToken ct)
    {
        await household.RevokeAsync(request.Token, ct);
        return NoContent();
    }

    [HttpGet("me"), Authorize(AuthenticationSchemes = HouseholdAuthentication.SchemeName)]
    public Task<HouseholdMeDto> Me(CancellationToken ct)
    {
        Require(HouseholdService.ProfileRead);
        return household.MeAsync(User.FindFirstValue(HouseholdAuthentication.LinkClaim)!, ct);
    }

    [HttpGet("summary"), Authorize(AuthenticationSchemes = HouseholdAuthentication.SchemeName)]
    public Task<HouseholdSummaryDto> Summary(CancellationToken ct)
    {
        var steps = Has(HouseholdService.StepsRead); var journey = Has(HouseholdService.JourneyRead);
        if (!steps && !journey) Require(HouseholdService.JourneyRead);
        return household.SummaryAsync(steps, journey, ct);
    }

    private bool Has(string scope) => User.HasClaim("scope", scope);
    private void Require(string scope)
    {
        if (!Has(scope)) throw new AppException("insufficient_scope", 403, "Household is not authorized to read this.");
    }
}

[ApiController, Authorize, Route("api/v1/integrations/household")]
public sealed class HouseholdLinksController(HouseholdService household) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<HouseholdLinkDto>> Links(CancellationToken ct) => household.LinksAsync(ct);

    [HttpDelete("{id}")]
    public async Task<IActionResult> Unlink(string id, CancellationToken ct) => await household.UnlinkAsync(id, ct) ? NoContent() : NotFound();
}
