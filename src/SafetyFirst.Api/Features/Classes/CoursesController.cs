using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Classes;

[Authorize, ApiController, Route("api/courses")]
public sealed class CoursesController(SafetyFirstDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var membership = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher", ct);
        if (membership is null) return Forbid();

        var courses = await db.Set<Course>().Where(c => c.OrganizationId == membership.OrganizationId)
            .OrderBy(c => c.Title).ThenBy(c => c.Code)
            .Select(c => new { c.Id, c.Title, c.Code }).ToListAsync(ct);
        return Ok(courses);
    }

    [HttpPost]
    public async Task<IActionResult> Create(CourseDetails input, CancellationToken ct)
    {
        var membership = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher", ct);
        if (membership is null) return Forbid();

        var course = new Course
        {
            OrganizationId = membership.OrganizationId,
            Title = input.Title.Trim(),
            Code = string.IsNullOrWhiteSpace(input.Code) ? null : input.Code.Trim().ToUpperInvariant()
        };
        db.Add(course);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict();
        }

        return Ok(new { course.Id, course.Title, course.Code });
    }
}

public sealed record CourseDetails([Required, StringLength(160)] string Title, [StringLength(40)] string? Code);
