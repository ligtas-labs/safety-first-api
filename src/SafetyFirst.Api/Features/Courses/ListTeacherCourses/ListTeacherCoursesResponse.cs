namespace SafetyFirst.Api.Features.Courses;

public sealed record ListTeacherCoursesResponse(Guid Id, string Title, string? Code, bool Unpublished, bool Assigned);
