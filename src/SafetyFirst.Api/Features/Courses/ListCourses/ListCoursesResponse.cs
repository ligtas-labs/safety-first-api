namespace SafetyFirst.Api.Features.Courses;

public sealed record ListCoursesResponse(Guid Id, string Title, string? Code, bool Unpublished);
