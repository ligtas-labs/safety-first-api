using Microsoft.AspNetCore.Mvc;

namespace SafetyFirst.Api.Features.Courses;

public sealed partial class CoursesController
{
    [HttpPost("{courseId:guid}/publish")]
    [EndpointSummary("Publish an organization course")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public Task<IActionResult> Publish(Guid courseId, CancellationToken ct) =>
        SetPublished(courseId, true, ct);
}
