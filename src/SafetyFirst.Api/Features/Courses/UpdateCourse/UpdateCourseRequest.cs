using System.ComponentModel.DataAnnotations;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Courses;

public sealed record UpdateCourseRequest([Required, StringLength(FieldLengths.CourseTitle)] string Title, [StringLength(FieldLengths.CourseCode)] string? Code);
