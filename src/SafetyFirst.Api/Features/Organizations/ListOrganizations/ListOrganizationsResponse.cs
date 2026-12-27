namespace SafetyFirst.Api.Features.Organizations;

public sealed record ListOrganizationsResponse(Guid Id, string Name, string Description, DateTimeOffset? DisabledAt);
