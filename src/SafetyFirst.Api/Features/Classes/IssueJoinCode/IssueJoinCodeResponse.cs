namespace SafetyFirst.Api.Features.Classes;

public sealed record IssueJoinCodeResponse(Guid Id, string? JoinCode, DateTimeOffset? CodeExpiresAt);
