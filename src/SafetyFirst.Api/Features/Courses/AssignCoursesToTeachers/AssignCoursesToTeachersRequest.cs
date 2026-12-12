using System.ComponentModel.DataAnnotations;

namespace SafetyFirst.Api.Features.Courses;

public sealed record AssignCoursesToTeachersRequest(
    [Required, MinLength(1), MaxLength(50)] Guid[] TeacherIds,
    [Required, MinLength(1), MaxLength(100)] Guid[] CourseIds);
