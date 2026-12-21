namespace SafetyFirst.Api.Features.Classes;

public sealed record CreateClassResponse(Guid Id, string JoinCode, DateTimeOffset? CodeExpiresAt);
