namespace SafetyFirst.Api.Features.Organizations;

public sealed record GetActivityResponse(int PendingRequests, int PendingInvitations, int ActiveTeachers, int ActiveStudents, string[] PendingInvitationEmails);
