using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Classes;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Courses;

[Authorize, ApiController, Route("api/courses")]
public sealed partial class CoursesController(SafetyFirstDbContext db) : ControllerBase
{
    private IQueryable<Course> AccessibleCourses(OrganizationMembership membership) =>
        db.Set<Course>().Where(c => c.OrganizationId == membership.OrganizationId
            && (membership.IsManager || db.TeacherCourseAssignments.Any(a =>
                a.TeacherId == membership.UserId && a.CourseId == c.Id)));

    private async Task<IActionResult> SetPublished(Guid courseId, bool published, CancellationToken ct)
    {
        var manager = await db.CallerModeratorMembership(User).SingleOrDefaultAsync(ct);
        if (manager is null) return Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var course = await Course.LockAsync(db, courseId, manager.OrganizationId, ct);
        if (course is null) return NotFound();
        if ((course.UnpublishedAt is null) == published) return NoContent();

        var now = DateTimeOffset.UtcNow;
        if (!published && await db.Set<Classroom>().Active().AnyAsync(c => c.CourseId == courseId, ct))
            return Problem(statusCode: 409, detail: "Archive the active class offerings before unpublishing this course.");

        course.UnpublishedAt = published ? null : now;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return NoContent();
    }

    private static string? NormalizeCode(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();
}
