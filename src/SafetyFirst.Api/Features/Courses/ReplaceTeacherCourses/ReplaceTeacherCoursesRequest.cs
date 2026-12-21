using System.ComponentModel.DataAnnotations;

namespace SafetyFirst.Api.Features.Courses;

public sealed record ReplaceTeacherCoursesRequest([Required, MaxLength(500)] Guid[] CourseIds);
