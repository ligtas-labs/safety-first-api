using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Common;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class OrganizationController
{
    [HttpGet("catalog")]
    public async Task<IActionResult> Catalog(CancellationToken ct,
        [FromQuery, Range(0, int.MaxValue)] int offset = 0, [FromQuery, Range(1, 50)] int limit = 10,
        [FromQuery, StringLength(FieldLengths.Search)] string? search = null,
        [FromQuery, RegularExpression("^(active|disabled)$")] string? status = null,
        [FromQuery, RegularExpression("^(name|created|status)$")] string sort = "name",
        [FromQuery, RegularExpression("^(asc|desc)$")] string direction = "asc")
    {
        if (!User.IsSuperadmin(config)) return Forbid();
        var schools = db.Organizations.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            schools = schools.Where(o => o.Name.ToLower().Contains(term));
        }
        if (status == "active") schools = schools.Where(o => o.DisabledAt == null);
        if (status == "disabled") schools = schools.Where(o => o.DisabledAt != null);
        var total = await schools.CountAsync(ct);
        var order = (sort, direction) switch
        {
            ("created", "asc") => schools.OrderBy(o => o.CreatedAt),
            ("created", _) => schools.OrderByDescending(o => o.CreatedAt),
            ("status", "asc") => schools.OrderBy(o => o.DisabledAt != null),
            ("status", _) => schools.OrderByDescending(o => o.DisabledAt != null),
            (_, "desc") => schools.OrderByDescending(o => o.Name),
            _ => schools.OrderBy(o => o.Name)
        };
        var items = await order.ThenBy(o => o.Id).Skip(offset).Take(limit)
            .Select(o => new GetOrganizationCatalogResponse(o.Id,
                o.Name,
                o.Description,
                o.DisabledAt,
                o.CreatedAt,
                db.Memberships.Count(m => m.OrganizationId == o.Id && !m.IsManager
                    && m.User.Role == "teacher" && m.SuspendedAt == null && m.User.DisabledAt == null),
                db.Memberships.Count(m => m.OrganizationId == o.Id
                    && m.User.Role == "student" && m.SuspendedAt == null && m.User.DisabledAt == null),
                db.Memberships.Where(m => m.OrganizationId == o.Id && m.IsManager
                        && m.User.Role == "organization_moderator")
                    .OrderBy(m => m.User.DisplayName).ThenBy(m => m.UserId)
                    .Select(m => new ModeratorSummary(m.UserId, m.User.DisplayName)).ToList())).ToListAsync(ct);
        return Ok(new PagedResult<GetOrganizationCatalogResponse>(items, total, offset, limit));
    }
}

public sealed record ModeratorSummary(Guid Id, string Name);

public sealed record GetOrganizationCatalogResponse(
    Guid Id,
    string Name,
    string Description,
    DateTimeOffset? DisabledAt,
    DateTimeOffset CreatedAt,
    int ActiveTeachers,
    int ActiveStudents,
    List<ModeratorSummary> Managers);
