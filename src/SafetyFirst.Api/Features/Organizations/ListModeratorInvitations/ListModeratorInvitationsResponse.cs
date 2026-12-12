namespace SafetyFirst.Api.Features.Organizations;

public sealed record ListModeratorInvitationsResponse(
    Guid Id,
    string Email,
    DateTimeOffset SentAt,
    DateTimeOffset ExpiresAt,
    Guid? ReplacesModeratorId,
    bool DeliveryFailed,
    string Status);
