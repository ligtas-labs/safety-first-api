namespace SafetyFirst.Api.Features.Identity;

public sealed record AccountOrganization(Guid Id, string Name, bool IsManager, DateTimeOffset? DisabledAt, DateTimeOffset? SuspendedAt);
