using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Courses;

public sealed partial class TeacherCourseAssignmentsController
{
    [HttpGet("~/api/courses/{courseId:guid}/teachers")]
    public async Task<IActionResult> ListTeachers(Guid courseId, CancellationToken ct)
    {
        var moderator = await Manager(ct);
        if (moderator is null) return Forbid();
        if (!await db.Set<Course>().AnyAsync(c => c.Id == courseId
            && c.OrganizationId == moderator.OrganizationId, ct))
            return NotFound();

        var assigned = db.TeacherCourseAssignments.Where(a => a.CourseId == courseId);
        return Ok(await SchoolTeachers(moderator.OrganizationId)
            .Where(m => m.SuspendedAt == null || assigned.Any(a => a.TeacherId == m.UserId))
            .OrderBy(m => m.User.DisplayName).ThenBy(m => m.UserId)
            .Select(m => new ListCourseTeachersResponse(m.UserId,
                m.User.DisplayName,
                m.User.Email,
                assigned.Any(a => a.TeacherId == m.UserId))).ToListAsync(ct));
    }
}

public sealed record ListCourseTeachersResponse(Guid Id, string DisplayName, string Email, bool Assigned);
