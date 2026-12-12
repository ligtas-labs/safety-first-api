using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Features.Organizations;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Courses;

public sealed partial class CoursesController
{
    [HttpPost]
    public async Task<IActionResult> Create(CreateCourseRequest input, CancellationToken ct)
    {
        var membership = await db.CallerModeratorMembership(User).SingleOrDefaultAsync(ct);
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

        return Ok(new CreateCourseResponse(course.Id, course.Title, course.Code));
    }
}

public sealed record CreateCourseRequest([Required, StringLength(FieldLengths.CourseTitle)] string Title, [StringLength(FieldLengths.CourseCode)] string? Code);

public sealed record CreateCourseResponse(Guid Id, string Title, string? Code);
