using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Common;
using SafetyFirst.Api.Features.Classes;
using SafetyFirst.Api.Features.Organizations;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Courses;

public sealed partial class CoursesController
{
    [HttpGet("catalog")]
    [EndpointSummary("List an offset page of organization courses")]
    [EndpointDescription("Courses are sorted by title, code, and ID. Moderators see organization courses. Teachers see their assigned courses. Active class counts cover the school for moderators and personal offerings for teachers.")]
    [ProducesResponseType<PagedResult<GetCourseCatalogResponse>>(200)]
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
            .Select(c => new GetCourseCatalogResponse(c.Id, c.Title, c.Code, activeClasses.Count(classroom => classroom.CourseId == c.Id), unpublished))
            .ToListAsync(ct);
        return Ok(new PagedResult<GetCourseCatalogResponse>(items, total, offset, limit));
    }
}
