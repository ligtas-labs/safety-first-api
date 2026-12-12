using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Courses;

public sealed partial class CoursesController
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct, [FromQuery] bool includeUnpublished = false)
    {
        var membership = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher" || (m.IsManager && m.User.Role == "organization_moderator"), ct);
        if (membership is null) return Forbid();

        var canViewUnpublished = includeUnpublished && membership.IsManager;
        var courses = await AccessibleCourses(membership).Where(c => canViewUnpublished || c.UnpublishedAt == null)
            .OrderBy(c => c.Title).ThenBy(c => c.Code)
            .Select(c => new ListCoursesResponse(c.Id, c.Title, c.Code, c.UnpublishedAt != null)).ToListAsync(ct);
        return Ok(courses);
    }
}

public sealed record ListCoursesResponse(Guid Id, string Title, string? Code, bool Unpublished);
