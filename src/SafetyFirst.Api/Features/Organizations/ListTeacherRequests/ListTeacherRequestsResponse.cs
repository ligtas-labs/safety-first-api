namespace SafetyFirst.Api.Features.Organizations;

public sealed record ListTeacherRequestsResponse(Guid UserId, string DisplayName, string Email, string Status, DateTimeOffset RequestedAt);
