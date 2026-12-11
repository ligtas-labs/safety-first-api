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
        db.CallerMembership(User).SingleOrDefaultAsync(m => m.IsManager && m.User.Role == "organization_moderator", ct);

    private IQueryable<OrganizationMembership> Teachers(Guid organizationId, Guid teacherId) =>
        SchoolTeachers(organizationId).Where(m => m.UserId == teacherId);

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
            .Select(m => new
            {
                id = m.UserId,
                m.User.DisplayName,
                m.User.Email,
                assigned = assigned.Any(a => a.TeacherId == m.UserId)
            }).ToListAsync(ct));
    }

    [HttpPut("~/api/courses/{courseId:guid}/teachers")]
    public async Task<IActionResult> ReplaceTeachers(Guid courseId, CourseTeacherSelection input, CancellationToken ct)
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

    [HttpPost("~/api/organization/members/course-assignments")]
    public async Task<IActionResult> AssignToTeachers(BulkTeacherCourseSelection input, CancellationToken ct)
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

    private IQueryable<OrganizationMembership> SchoolTeachers(Guid organizationId) =>
        db.Memberships.Where(m => m.OrganizationId == organizationId && !m.IsManager
            && m.User.Role == "teacher" && m.User.DisabledAt == null);

    private Task<int> LockAssignments(Guid organizationId, CancellationToken ct) =>
        db.Organizations.Where(o => o.Id == organizationId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.Name, o => o.Name), ct);

    private static bool DistinctIds(Guid[] ids) =>
        !ids.Contains(Guid.Empty) && ids.Distinct().Count() == ids.Length;

}

public sealed record TeacherCourseOption(Guid Id, string Title, string? Code, bool Unpublished, bool Assigned);
public sealed record TeacherCourseSelection([Required, MaxLength(500)] Guid[] CourseIds);

public sealed record CourseTeacherSelection([Required, MaxLength(500)] Guid[] TeacherIds);
public sealed record BulkTeacherCourseSelection(
    [Required, MinLength(1), MaxLength(50)] Guid[] TeacherIds,
    [Required, MinLength(1), MaxLength(100)] Guid[] CourseIds);
