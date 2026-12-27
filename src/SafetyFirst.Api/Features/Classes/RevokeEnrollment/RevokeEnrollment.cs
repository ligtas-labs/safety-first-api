using Microsoft.AspNetCore.Mvc;

namespace SafetyFirst.Api.Features.Classes;

public sealed partial class ClassesController
{
    [HttpPost("{classId:guid}/enrollments/{enrollmentId:guid}/revoke")]
    [EndpointSummary("Revoke an approved enrollment")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public Task<IActionResult> Revoke(Guid classId, Guid enrollmentId, CancellationToken ct) =>
        DecideEnrollment(classId, [enrollmentId], "approved", "revoked", ct);
}
