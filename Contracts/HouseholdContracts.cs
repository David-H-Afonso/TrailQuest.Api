namespace TrailQuest.Api.Contracts;

public sealed record HouseholdAuthorizeRequest(string ClientId, string RedirectUri, string State, string CodeChallenge,
    string CodeChallengeMethod, IReadOnlyList<string> Scopes, bool Approved);
public sealed record HouseholdAuthorizeDto(string RedirectUrl);
public sealed record HouseholdTokenRequest(string GrantType, string ClientId, string? RedirectUri = null, string? Code = null,
    string? CodeVerifier = null, string? RefreshToken = null);
public sealed record HouseholdRevokeRequest(string Token);
public sealed record HouseholdAccountDto(string Id, string DisplayName);
public sealed record HouseholdTokenDto(string TokenType, string AccessToken, int ExpiresIn, string RefreshToken, int RefreshExpiresIn,
    string Scope, string ConnectionId, HouseholdAccountDto Account, bool PersistentRefreshGrant);
public sealed record HouseholdMeDto(string ConnectionId, HouseholdAccountDto Account, IReadOnlyList<string> Scopes);
public sealed record HouseholdLinkDto(string Id, IReadOnlyList<string> Scopes, DateTimeOffset CreatedAtUtc, DateTimeOffset? LastUsedAtUtc);

/// <summary>Everything Household can read. Health metrics, activities and GPS tracks are never part of it.</summary>
public sealed record HouseholdSummaryDto(DateOnly Date, HouseholdStepsDto? Steps, HouseholdJourneyDto? Journey);
public sealed record HouseholdStepsDto(int Today, int Goal, double DistanceKm);
public sealed record HouseholdJourneyDto(string Name, string Region, double DistanceKm, double TotalKm, double ProgressPercent,
    string? NextCheckpoint, double NextCheckpointRemainingKm);
