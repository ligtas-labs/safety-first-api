using System.ComponentModel.DataAnnotations;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Organizations;

public sealed record CreateOrganizationRequest([Required, StringLength(FieldLengths.OrganizationName)] string Name, [StringLength(FieldLengths.OrganizationDescription)] string Description,
    [RegularExpression("^[A-Za-z]{2,3}$")] string? JoinCodePrefix = null);
