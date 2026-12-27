using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Features.Courses;

namespace SafetyFirst.Api.Features.Classes;

public sealed partial class ClassesController
{
    [HttpPost("{classId:guid}/archive")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Archive(Guid classId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var classes = await OwnedActiveClass(classId, ct);
        if (classes is null) return Forbid();

        var owner = await classes.Select(c => new { c.OrganizationId, c.TeacherId, c.CourseId }).SingleOrDefaultAsync(ct);
        if (owner?.OrganizationId is not { } organizationId) return NotFound();

        // Match the lock order used by class creation and republishing.
        var membership = await TeacherCourseAssignment.LockTeacherAsync(db, owner.TeacherId, organizationId, ct);
        if (membership is null || membership.SuspendedAt is not null) return Forbid();
        if (owner.CourseId is { } courseId && await Course.LockAsync(db, courseId, organizationId, ct) is null)
            return NotFound();

        var archivedAt = DateTimeOffset.UtcNow;
        var changed = await classes.Where(c => c.CourseId == owner.CourseId).ExecuteUpdateAsync(set => set
            .SetProperty(c => c.ArchivedAt, archivedAt), ct);
        if (changed != 1) return NotFound();

        await transaction.CommitAsync(ct);
        return NoContent();
    }
}
