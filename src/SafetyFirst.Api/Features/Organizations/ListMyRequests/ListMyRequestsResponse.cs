namespace SafetyFirst.Api.Features.Organizations;

public sealed record ListMyRequestsResponse(Guid OrganizationId, string Name, string Status, DateTimeOffset RequestedAt);
