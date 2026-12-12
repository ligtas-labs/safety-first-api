using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Courses;

public sealed partial class TeacherCourseAssignmentsController
{
    [HttpPut]
    public async Task<IActionResult> Replace(Guid teacherId, ReplaceTeacherCoursesRequest input, CancellationToken ct)
    {
        var manager = await Manager(ct);
        if (manager is null) return Forbid();

        var requested = input.CourseIds.ToHashSet();
        if (requested.Count != input.CourseIds.Length || requested.Contains(Guid.Empty))
            return BadRequest("Select distinct courses.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAssignments(manager.OrganizationId, ct);
        if (await TeacherCourseAssignment.LockTeacherAsync(db, teacherId, manager.OrganizationId, ct) is null
            || !await Teachers(manager.OrganizationId, teacherId).AnyAsync(ct))
            return NotFound();

        var assignments = db.TeacherCourseAssignments.Where(a => a.TeacherId == teacherId);
        var existing = (await assignments.Select(a => a.CourseId).ToListAsync(ct)).ToHashSet();
        var additions = requested.Except(existing).ToArray();
        var validAdditions = await db.Set<Course>().Where(c => c.OrganizationId == manager.OrganizationId
            && c.UnpublishedAt == null && additions.Contains(c.Id)).CountAsync(ct);
        if (validAdditions != additions.Length)
            return Problem(statusCode: 409, detail: "Select published courses from your organization.");

        await assignments.Where(a => !input.CourseIds.Contains(a.CourseId)).ExecuteDeleteAsync(ct);
        db.TeacherCourseAssignments.AddRange(additions.Select(courseId =>
            new TeacherCourseAssignment { TeacherId = teacherId, CourseId = courseId }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return NoContent();
    }
}

public sealed record ReplaceTeacherCoursesRequest([Required, MaxLength(500)] Guid[] CourseIds);
