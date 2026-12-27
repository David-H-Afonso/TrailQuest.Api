using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TrailQuest.Api.Application;
using TrailQuest.Api.Contracts;

namespace TrailQuest.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AccountsController(AccountService accounts) : ControllerBase
{
    [HttpGet("session")]
    public Task<SessionDto> Session(CancellationToken cancellationToken) => accounts.GetSessionAsync(User, cancellationToken);

    [HttpPost("setup")]
    [EnableRateLimiting("accounts")]
    public async Task<IActionResult> Setup(CreateUserRequest request, CancellationToken cancellationToken)
    {
        await accounts.CreateAsync(request, true, cancellationToken);
        var principal = await accounts.LoginAsync(new LoginRequest { Username = request.Username, Password = request.Password }, User, Device, cancellationToken);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        return Ok(await accounts.GetSessionAsync(principal, cancellationToken));
    }

    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var principal = await accounts.LoginAsync(request, User, Device, cancellationToken);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        return Ok(await accounts.GetSessionAsync(principal, cancellationToken));
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        await accounts.LogoutAsync(User, cancellationToken);
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    [Authorize]
    [EnableRateLimiting("accounts")]
    [HttpPost("password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        await accounts.ChangePasswordAsync(request, User, cancellationToken);
        return NoContent();
    }

    [Authorize]
    [EnableRateLimiting("accounts")]
    [HttpPut("email")]
    public Task<UserDto> UpdateEmail(UpdateEmailRequest request, CancellationToken cancellationToken) => accounts.UpdateEmailAsync(request, cancellationToken);

    [Authorize]
    [HttpGet("sessions")]
    public Task<IReadOnlyList<UserSessionDto>> Sessions(CancellationToken cancellationToken) => accounts.ListSessionsAsync(User, cancellationToken);

    [Authorize]
    [HttpDelete("sessions/{id}")]
    public async Task<IActionResult> CloseSession(string id, CancellationToken cancellationToken)
    {
        await accounts.CloseSessionAsync(id, cancellationToken);
        return NoContent();
    }

    [Authorize]
    [HttpDelete("sessions")]
    public async Task<IActionResult> CloseOtherSessions(CancellationToken cancellationToken)
    {
        await accounts.CloseOtherSessionsAsync(User, cancellationToken);
        return NoContent();
    }

    [Authorize(Roles = "Owner")]
    [HttpGet("users")]
    public Task<IReadOnlyList<UserDto>> Users(CancellationToken cancellationToken) => accounts.ListUsersAsync(cancellationToken);

    [Authorize(Roles = "Owner")]
    [EnableRateLimiting("accounts")]
    [HttpPost("users")]
    public Task<UserDto> CreateUser(CreateUserRequest request, CancellationToken cancellationToken) => accounts.CreateAsync(request, false, cancellationToken);

    [Authorize(Roles = "Owner")]
    [EnableRateLimiting("accounts")]
    [HttpPost("users/{id}/password")]
    public async Task<IActionResult> ResetPassword(string id, ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        await accounts.ResetPasswordAsync(id, request, User, cancellationToken);
        return NoContent();
    }

    private string? Device => Request.Headers.UserAgent.ToString() is { Length: > 0 } agent ? agent : null;
}
