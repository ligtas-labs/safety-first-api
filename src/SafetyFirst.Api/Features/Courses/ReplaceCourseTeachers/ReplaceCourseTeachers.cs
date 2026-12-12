using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Courses;

public sealed partial class TeacherCourseAssignmentsController
{
    [HttpPut("~/api/courses/{courseId:guid}/teachers")]
    public async Task<IActionResult> ReplaceTeachers(Guid courseId, ReplaceCourseTeachersRequest input, CancellationToken ct)
    {
        var moderator = await Manager(ct);
        if (moderator is null) return Forbid();
        if (!DistinctIds(input.TeacherIds)) return BadRequest("Select distinct teachers.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAssignments(moderator.OrganizationId, ct);
        var course = await db.Set<Course>().SingleOrDefaultAsync(c => c.Id == courseId
            && c.OrganizationId == moderator.OrganizationId, ct);
        if (course is null) return NotFound();
        var assignments = db.TeacherCourseAssignments.Where(a => a.CourseId == courseId);
        var existing = await assignments.Select(a => a.TeacherId).ToArrayAsync(ct);
        var additions = input.TeacherIds.Except(existing).ToArray();
        var affected = additions.Concat(existing.Except(input.TeacherIds)).Order().ToArray();

        foreach (var teacherId in affected)
            await TeacherCourseAssignment.LockTeacherAsync(db, teacherId, moderator.OrganizationId, ct);

        var eligible = SchoolTeachers(moderator.OrganizationId);
        var validTeachers = await eligible.CountAsync(m => input.TeacherIds.Contains(m.UserId), ct);
        var activeAdditions = await eligible.CountAsync(m => additions.Contains(m.UserId) && m.SuspendedAt == null, ct);
        if (validTeachers != input.TeacherIds.Length || activeAdditions != additions.Length
            || course.UnpublishedAt != null && additions.Length > 0)
            return Problem(statusCode: 409, detail: "Select eligible teachers from your organization for a published course.");

        await assignments.Where(a => !input.TeacherIds.Contains(a.TeacherId)).ExecuteDeleteAsync(ct);
        db.TeacherCourseAssignments.AddRange(additions.Select(teacherId =>
            new TeacherCourseAssignment { TeacherId = teacherId, CourseId = courseId }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return NoContent();
    }
}

public sealed record ReplaceCourseTeachersRequest([Required, MaxLength(500)] Guid[] TeacherIds);
