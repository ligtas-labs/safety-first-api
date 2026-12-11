using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Classes;
using SafetyFirst.Api.Features.Organizations;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Courses;

[Authorize, ApiController, Route("api/courses")]
public sealed class CoursesController(SafetyFirstDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct, [FromQuery] bool includeUnpublished = false)
    {
        var membership = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher" || (m.IsManager && m.User.Role == "organization_moderator"), ct);
        if (membership is null) return Forbid();

        var canViewUnpublished = includeUnpublished && membership.IsManager;
        var courses = await AccessibleCourses(membership).Where(c => canViewUnpublished || c.UnpublishedAt == null)
            .OrderBy(c => c.Title).ThenBy(c => c.Code)
            .Select(c => new { c.Id, c.Title, c.Code, unpublished = c.UnpublishedAt != null }).ToListAsync(ct);
        return Ok(courses);
    }

    [HttpGet("catalog")]
    [EndpointSummary("List an offset page of organization courses")]
    [EndpointDescription("Courses are sorted by title, code, and ID. Moderators see organization courses. Teachers see their assigned courses. Active class counts cover the school for moderators and personal offerings for teachers.")]
    [ProducesResponseType<CourseCatalogPage>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<IActionResult> Catalog(CancellationToken ct,
        [FromQuery, Range(0, int.MaxValue)] int offset = 0,
        [FromQuery, Range(1, 50)] int limit = 10,
        [FromQuery, StringLength(FieldLengths.Search)] string? search = null,
        [FromQuery, RegularExpression("^(all|with-classes|without-classes)$")] string activity = "all",
        [FromQuery, RegularExpression("^(title|code|classes)$")] string sort = "title",
        [FromQuery, RegularExpression("^(asc|desc)$")] string direction = "asc",
        [FromQuery] bool unpublished = false)
    {
        var membership = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher" || (m.IsManager && m.User.Role == "organization_moderator"), ct);
        if (membership is null) return Forbid();

        if (unpublished && !membership.IsManager) return Forbid();
        var courses = AccessibleCourses(membership).Where(c => (c.UnpublishedAt != null) == unpublished);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            courses = courses.Where(c => c.Title.ToLower().Contains(term)
                || (c.Code != null && c.Code.ToLower().Contains(term)));
        }

        var activeClasses = db.Set<Classroom>().Active().Where(c => c.OrganizationId == membership.OrganizationId
            && (membership.IsManager || c.TeacherId == membership.UserId));
        if (activity == "with-classes")
            courses = courses.Where(c => activeClasses.Any(classroom => classroom.CourseId == c.Id));
        else if (activity == "without-classes")
            courses = courses.Where(c => !activeClasses.Any(classroom => classroom.CourseId == c.Id));

        var total = await courses.CountAsync(ct);
        var descending = direction == "desc";
        var ordered = sort switch
        {
            "code" => descending ? courses.OrderByDescending(c => c.Code) : courses.OrderBy(c => c.Code),
            "classes" => descending
                ? courses.OrderByDescending(c => activeClasses.Count(classroom => classroom.CourseId == c.Id))
                : courses.OrderBy(c => activeClasses.Count(classroom => classroom.CourseId == c.Id)),
            _ => descending ? courses.OrderByDescending(c => c.Title) : courses.OrderBy(c => c.Title)
        };
        var items = await ordered.ThenBy(c => c.Title).ThenBy(c => c.Code).ThenBy(c => c.Id)
            .Skip(offset).Take(limit)
            .Select(c => new CourseCatalogItem(c.Id, c.Title, c.Code, activeClasses.Count(classroom => classroom.CourseId == c.Id), unpublished))
            .ToListAsync(ct);
        return Ok(new CourseCatalogPage(items, total, offset, limit));
    }

    private IQueryable<Course> AccessibleCourses(OrganizationMembership membership) =>
        db.Set<Course>().Where(c => c.OrganizationId == membership.OrganizationId
            && (membership.IsManager || db.TeacherCourseAssignments.Any(a =>
                a.TeacherId == membership.UserId && a.CourseId == c.Id)));

    [HttpPost]
    public async Task<IActionResult> Create(CourseDetails input, CancellationToken ct)
    {
        var membership = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "organization_moderator" && m.IsManager, ct);
        if (membership is null) return Forbid();

        var course = new Course
        {
            OrganizationId = membership.OrganizationId,
            Title = input.Title.Trim(),
            Code = NormalizeCode(input.Code)
        };
        db.Add(course);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict();
        }

        return Ok(new { course.Id, course.Title, course.Code });
    }

    [HttpPatch("{courseId:guid}")]
    [EndpointSummary("Edit an organization course")]
    [EndpointDescription("Only organization managers can edit the title and code of a shared course. Its ID and linked class offerings are preserved.")]
    [ProducesResponseType(204)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Update(Guid courseId, CourseDetails input, CancellationToken ct)
    {
        var manager = await db.CallerMembership(User)
            .SingleOrDefaultAsync(m => m.IsManager && m.User.Role == "organization_moderator", ct);
        if (manager is null) return Forbid();

        var course = await db.Set<Course>().SingleOrDefaultAsync(
            c => c.Id == courseId && c.OrganizationId == manager.OrganizationId && c.UnpublishedAt == null, ct);
        if (course is null) return NotFound();

        course.Title = input.Title.Trim();
        course.Code = NormalizeCode(input.Code);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problem(statusCode: 409, detail: "A course in this organization already uses that code.");
        }

        return NoContent();
    }

    [HttpPost("{courseId:guid}/unpublish")]
    [EndpointSummary("Unpublish an organization course")]
    [EndpointDescription("Organization managers can unpublish courses after their active offerings have ended or been archived. Linked records are preserved.")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public Task<IActionResult> Unpublish(Guid courseId, CancellationToken ct) =>
        SetPublished(courseId, false, ct);

    [HttpPost("{courseId:guid}/publish")]
    [EndpointSummary("Publish an organization course")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public Task<IActionResult> Publish(Guid courseId, CancellationToken ct) =>
        SetPublished(courseId, true, ct);

    private async Task<IActionResult> SetPublished(Guid courseId, bool published, CancellationToken ct)
    {
        var manager = await db.CallerMembership(User)
            .SingleOrDefaultAsync(m => m.IsManager && m.User.Role == "organization_moderator", ct);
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

public sealed record CourseDetails([Required, StringLength(FieldLengths.CourseTitle)] string Title, [StringLength(FieldLengths.CourseCode)] string? Code);


public sealed record CourseCatalogItem(Guid Id, string Title, string? Code, int ActiveClassCount, bool Unpublished);
public sealed record CourseCatalogPage(IReadOnlyList<CourseCatalogItem> Items, int Total, int Offset, int Limit);
