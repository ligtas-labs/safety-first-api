using System.ComponentModel.DataAnnotations;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Classes;

public sealed record UpdateClassRequest(
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    [StringLength(FieldLengths.ClassStub)] string? StubCode) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartsOn is null && EndsOn is null) yield break;
        if (StartsOn is null || EndsOn is null || EndsOn < StartsOn)
            yield return new ValidationResult("Enter both dates, with the end date on or after the start date.", [nameof(StartsOn), nameof(EndsOn)]);
    }
}
