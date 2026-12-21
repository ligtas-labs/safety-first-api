using System.ComponentModel.DataAnnotations;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Classes;

public sealed record CreateClassRequest(
    Guid? CourseId,
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    [StringLength(FieldLengths.ClassStub)] string? StubCode);
