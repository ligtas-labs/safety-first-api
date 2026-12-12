using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Courses;

public sealed partial class TeacherCourseAssignmentsController
{
    [HttpGet]
    public async Task<IActionResult> List(Guid teacherId, CancellationToken ct)
    {
        var manager = await Manager(ct);
        if (manager is null) return Forbid();
        if (!await Teachers(manager.OrganizationId, teacherId).AnyAsync(ct)) return NotFound();

        var assignments = db.TeacherCourseAssignments.Where(a => a.TeacherId == teacherId);
        return Ok(await db.Set<Course>()
            .Where(c => c.OrganizationId == manager.OrganizationId
                && (c.UnpublishedAt == null || assignments.Any(a => a.CourseId == c.Id)))
            .OrderBy(c => c.Title).ThenBy(c => c.Code).ThenBy(c => c.Id)
            .Select(c => new TeacherCourseOption(c.Id, c.Title, c.Code, c.UnpublishedAt != null,
                assignments.Any(a => a.CourseId == c.Id)))
            .ToListAsync(ct));
    }
}

public sealed record TeacherCourseOption(Guid Id, string Title, string? Code, bool Unpublished, bool Assigned);
