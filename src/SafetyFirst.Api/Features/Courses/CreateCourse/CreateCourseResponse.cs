namespace SafetyFirst.Api.Features.Courses;

public sealed record CreateCourseResponse(Guid Id, string Title, string? Code);
