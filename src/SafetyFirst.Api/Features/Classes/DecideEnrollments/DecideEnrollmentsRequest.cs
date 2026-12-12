using System.ComponentModel.DataAnnotations;

namespace SafetyFirst.Api.Features.Classes;

public sealed record DecideEnrollmentsRequest(
    [Required, MinLength(1), MaxLength(50)] Guid[] EnrollmentIds,
    [Required, RegularExpression("^(approve|deny|revoke)$")] string Action);
