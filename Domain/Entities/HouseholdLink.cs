namespace TrailQuest.Api.Domain.Entities;

public sealed class HouseholdLink
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string UserId { get; set; } = "";
    public string Scopes { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? LastUsedAtUtc { get; set; }

    // Only while the one-time code is waiting to be exchanged.
    public string? CodeHash { get; set; }
    public string? CodeChallenge { get; set; }
    public string? RedirectUri { get; set; }
    public DateTimeOffset? CodeExpiresAtUtc { get; set; }

    public string? RefreshTokenHash { get; set; }
}

public sealed class HouseholdAccessToken
{
    public string TokenHash { get; set; } = "";
    public string LinkId { get; set; } = "";
    public DateTimeOffset ExpiresAtUtc { get; set; }
}
