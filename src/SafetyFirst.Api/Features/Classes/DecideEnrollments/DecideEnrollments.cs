using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Classes;

public sealed partial class ClassesController
{
    [HttpPost("{classId:guid}/enrollments/batch")]
    public async Task<IActionResult> DecideEnrollments(Guid classId, DecideEnrollmentsRequest input, CancellationToken ct)
    {
        var ids = input.EnrollmentIds.Distinct().ToArray();
        if (ids.Length != input.EnrollmentIds.Length || ids.Contains(Guid.Empty))
            return BadRequest("Select distinct enrollments.");

        var (required, next) = input.Action switch
        {
            "approve" => ("pending", "approved"),
            "deny" => ("pending", "denied"),
            _ => ("approved", "revoked")
        };
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var result = await DecideEnrollment(classId, ids, required, next, ct);
        if (result is NoContentResult) await transaction.CommitAsync(ct);
        return result;
    }
}

public sealed record DecideEnrollmentsRequest(
    [Required, MinLength(1), MaxLength(50)] Guid[] EnrollmentIds,
    [Required, RegularExpression("^(approve|deny|revoke)$")] string Action);
