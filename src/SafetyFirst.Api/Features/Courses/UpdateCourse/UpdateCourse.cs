using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Features.Organizations;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Courses;

public sealed partial class CoursesController
{
    [HttpPatch("{courseId:guid}")]
    [EndpointSummary("Edit an organization course")]
    [EndpointDescription("Only organization moderators can edit the title and code of a shared course. Its ID and linked class offerings are preserved.")]
    [ProducesResponseType(204)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Update(Guid courseId, UpdateCourseRequest input, CancellationToken ct)
    {
        var manager = await db.CallerModeratorMembership(User).SingleOrDefaultAsync(ct);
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
}

public sealed record UpdateCourseRequest([Required, StringLength(FieldLengths.CourseTitle)] string Title, [StringLength(FieldLengths.CourseCode)] string? Code);
