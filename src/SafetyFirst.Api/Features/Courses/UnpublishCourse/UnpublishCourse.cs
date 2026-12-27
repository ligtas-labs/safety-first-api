using Microsoft.AspNetCore.Mvc;

namespace SafetyFirst.Api.Features.Courses;

public sealed partial class CoursesController
{
    [HttpPost("{courseId:guid}/unpublish")]
    [EndpointSummary("Unpublish an organization course")]
    [EndpointDescription("Organization moderators can unpublish courses after their active offerings have ended or been archived. Linked records are preserved.")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public Task<IActionResult> Unpublish(Guid courseId, CancellationToken ct) =>
        SetPublished(courseId, false, ct);
}
