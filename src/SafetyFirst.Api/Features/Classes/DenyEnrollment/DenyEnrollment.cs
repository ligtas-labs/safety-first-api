using Microsoft.AspNetCore.Mvc;

namespace SafetyFirst.Api.Features.Classes;

public sealed partial class ClassesController
{
    [HttpPost("{classId:guid}/enrollments/{enrollmentId:guid}/deny")]
    [EndpointSummary("Deny a pending enrollment")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public Task<IActionResult> Deny(Guid classId, Guid enrollmentId, CancellationToken ct) =>
        DecideEnrollment(classId, [enrollmentId], "pending", "denied", ct);
}
