namespace SafetyFirst.Api.Features.Organizations;

public sealed record ListMembersResponse(
    Guid Id,
    string DisplayName,
    string Email,
    string Role,
    bool IsManager,
    DateTimeOffset JoinedAt,
    bool Suspended,
    bool Disabled);
