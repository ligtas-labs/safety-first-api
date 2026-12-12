using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Features.Courses;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Classes;

public sealed partial class ClassesController
{
    [HttpPost("{classId:guid}/republish")]
    [ProducesResponseType(204)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<IActionResult> Republish(Guid classId, RepublishClassRequest input, CancellationToken ct)
    {
        var teacher = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher" && !m.IsManager, ct);
        if (teacher is null) return Forbid();

        var archived = ArchivedClasses().Where(c => c.CourseId != null && c.Id == classId && c.TeacherId == teacher.UserId
            && c.OrganizationId == teacher.OrganizationId);
        var schedule = await archived.Select(c => new { c.CourseId, c.StartsOn, c.EndsOn, c.Term }).SingleOrDefaultAsync(ct);
        if (schedule?.CourseId is not { } courseId) return NotFound();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await TeacherCourseAssignment.LockTeacherAsync(db, teacher.UserId, teacher.OrganizationId, ct) is null)
            return Forbid();
        var course = await Course.LockAsync(db, courseId, teacher.OrganizationId, ct);
        if (course is null) return NotFound();
        if (course.UnpublishedAt is not null)
            return Problem(statusCode: 409, detail: "Publish the course before republishing this class.");
        if (!await TeacherCourseAssignment.AllowsClassAsync(db, teacher, courseId, ct))
            return Forbid();
        var end = input.EndsOn ?? schedule.EndsOn;
        if (end is { } date && (date < ClassroomQueries.PhilippineToday() || (schedule.StartsOn is { } startDate && date < startDate)))
            return BadRequest("Set an end date on or after today and the class start date.");

        var term = schedule.StartsOn is { } start && end is { } finish
            ? FormatTerm(start, finish)
            : schedule.Term;
        var changed = await archived.Where(c => c.CourseId == courseId).ExecuteUpdateAsync(set => set
            .SetProperty(c => c.ArchivedAt, (DateTimeOffset?)null)
            .SetProperty(c => c.EndsOn, end)
            .SetProperty(c => c.Term, term), ct);
        await transaction.CommitAsync(ct);
        return changed == 1 ? NoContent() : NotFound();
    }
}

public sealed record RepublishClassRequest(DateOnly? EndsOn);
