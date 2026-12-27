namespace TrailQuest.Api.Domain.Entities;

public sealed class UserSession
{
    public string IdHash { get; set; } = "";
    public string UserId { get; set; } = "";
    public string? Device { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset LastUsedAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
}
