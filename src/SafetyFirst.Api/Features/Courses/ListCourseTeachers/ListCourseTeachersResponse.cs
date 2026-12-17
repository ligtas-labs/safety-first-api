namespace SafetyFirst.Api.Features.Courses;

public sealed record ListCourseTeachersResponse(Guid Id, string DisplayName, string Email, bool Assigned);
