using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Courses;

[Authorize, ApiController, Route("api/organization/members/{teacherId:guid}/courses")]
public sealed class TeacherCourseAssignmentsController(SafetyFirstDbContext db) : ControllerBase
{
    private Task<OrganizationMembership?> Manager(CancellationToken ct) =>
        db.CallerMembership(User).SingleOrDefaultAsync(m => m.IsManager && m.User.Role == "teacher", ct);

    private IQueryable<OrganizationMembership> Teachers(Guid organizationId, Guid teacherId) =>
        db.Memberships.Where(m => m.OrganizationId == organizationId && m.UserId == teacherId
            && !m.IsManager && m.User.Role == "teacher" && m.User.DisabledAt == null);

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

    [HttpPut]
    public async Task<IActionResult> Replace(Guid teacherId, TeacherCourseSelection input, CancellationToken ct)
    {
        var manager = await Manager(ct);
        if (manager is null) return Forbid();

        var requested = input.CourseIds.ToHashSet();
        if (requested.Count != input.CourseIds.Length || requested.Contains(Guid.Empty))
            return BadRequest("Select distinct courses.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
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

public sealed record TeacherCourseOption(Guid Id, string Title, string? Code, bool Unpublished, bool Assigned);
public sealed record TeacherCourseSelection([Required, MaxLength(500)] Guid[] CourseIds);
