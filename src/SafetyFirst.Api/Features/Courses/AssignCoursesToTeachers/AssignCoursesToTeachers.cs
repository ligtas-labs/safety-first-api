using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Courses;

public sealed partial class TeacherCourseAssignmentsController
{
    [HttpPost("~/api/organization/members/course-assignments")]
    public async Task<IActionResult> AssignToTeachers(AssignCoursesToTeachersRequest input, CancellationToken ct)
    {
        var moderator = await Manager(ct);
        if (moderator is null) return Forbid();
        if (!DistinctIds(input.TeacherIds) || !DistinctIds(input.CourseIds))
            return BadRequest("Select distinct teachers and courses.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAssignments(moderator.OrganizationId, ct);
        foreach (var teacherId in input.TeacherIds.Order())
            await TeacherCourseAssignment.LockTeacherAsync(db, teacherId, moderator.OrganizationId, ct);

        var teachers = await SchoolTeachers(moderator.OrganizationId)
            .CountAsync(m => input.TeacherIds.Contains(m.UserId) && m.SuspendedAt == null, ct);
        var courseCount = await db.Set<Course>().CountAsync(c => c.OrganizationId == moderator.OrganizationId
            && c.UnpublishedAt == null && input.CourseIds.Contains(c.Id), ct);
        if (teachers != input.TeacherIds.Length || courseCount != input.CourseIds.Length)
            return Problem(statusCode: 409, detail: "Select active teachers and published courses from your organization.");

        var existing = (await db.TeacherCourseAssignments
            .Where(a => input.TeacherIds.Contains(a.TeacherId) && input.CourseIds.Contains(a.CourseId))
            .Select(a => new { a.TeacherId, a.CourseId }).ToListAsync(ct))
            .Select(a => (a.TeacherId, a.CourseId)).ToHashSet();
        db.TeacherCourseAssignments.AddRange(from teacherId in input.TeacherIds
                                             from courseId in input.CourseIds
                                             where !existing.Contains((teacherId, courseId))
                                             select new TeacherCourseAssignment { TeacherId = teacherId, CourseId = courseId });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return NoContent();
    }
}

public sealed record AssignCoursesToTeachersRequest(
    [Required, MinLength(1), MaxLength(50)] Guid[] TeacherIds,
    [Required, MinLength(1), MaxLength(100)] Guid[] CourseIds);
