namespace SafetyFirst.Api.Features.Organizations;

public sealed record DirectoryMember(Guid Id, string DisplayName, string Role, bool IsManager, DateTimeOffset? SuspendedAt);
