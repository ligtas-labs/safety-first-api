using System.ComponentModel.DataAnnotations;

namespace SafetyFirst.Api.Features.Courses;

public sealed record ReplaceCourseTeachersRequest([Required, MaxLength(500)] Guid[] TeacherIds);
