namespace SafetyFirst.Api.Features.Organizations;

public sealed record GetInvitationCatalogResponse(
    Guid Id,
    string Email,
    DateTimeOffset SentAt,
    DateTimeOffset ExpiresAt,
    Guid OrganizationId,
    Guid? ReplacesModeratorId,
    string OrganizationName,
    bool OrganizationDisabled,
    bool DeliveryFailed,
    string Status);
