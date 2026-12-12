using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Common;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class OrganizationMembersController
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct,
        [FromQuery, Range(0, int.MaxValue)] int offset = 0, [FromQuery, Range(1, 50)] int limit = 10,
        [FromQuery, StringLength(FieldLengths.Search)] string? search = null,
        [FromQuery, RegularExpression("^(teacher|student|manager)$")] string? role = null,
        [FromQuery, RegularExpression("^(active|inactive)$")] string? status = null,
        [FromQuery, RegularExpression("^(name|joined|role|status)$")] string sort = "name",
        [FromQuery, RegularExpression("^(asc|desc)$")] string direction = "asc")
    {
        if (!await Managers.AnyAsync(ct)) return Forbid();
        var members = SchoolMembers.Where(m => m.User.Role == "teacher" || m.User.Role == "student");
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            members = members.Where(m => m.User.DisplayName.ToLower().Contains(term)
                || m.User.Email.ToLower().Contains(term));
        }
        if (role == "manager") members = members.Where(m => m.IsManager);
        else members = members.Where(m => !m.IsManager && (role == null || m.User.Role == role));
        if (status == "active") members = members.Where(m => m.SuspendedAt == null && m.User.DisabledAt == null);
        if (status == "inactive") members = members.Where(m => m.SuspendedAt != null || m.User.DisabledAt != null);
        var total = await members.CountAsync(ct);
        var order = (sort, direction) switch
        {
            ("joined", "asc") => members.OrderBy(m => m.JoinedAt),
            ("joined", _) => members.OrderByDescending(m => m.JoinedAt),
            ("role", "asc") => members.OrderBy(m => m.IsManager ? "manager" : m.User.Role),
            ("role", _) => members.OrderByDescending(m => m.IsManager ? "manager" : m.User.Role),
            ("status", "asc") => members.OrderBy(m => m.SuspendedAt != null || m.User.DisabledAt != null),
            ("status", _) => members.OrderByDescending(m => m.SuspendedAt != null || m.User.DisabledAt != null),
            (_, "desc") => members.OrderByDescending(m => m.User.DisplayName),
            _ => members.OrderBy(m => m.User.DisplayName)
        };
        var items = await order.ThenBy(m => m.UserId).Skip(offset).Take(limit)
            .Select(m => new ListMembersResponse(m.UserId,
                m.User.DisplayName,
                m.User.Email,
                m.User.Role,
                m.IsManager,
                m.JoinedAt,
                m.SuspendedAt != null,
                m.User.DisabledAt != null)).ToListAsync(ct);
        return Ok(new PagedResult<ListMembersResponse>(items, total, offset, limit));
    }
}

public sealed record ListMembersResponse(
    Guid Id,
    string DisplayName,
    string Email,
    string Role,
    bool IsManager,
    DateTimeOffset JoinedAt,
    bool Suspended,
    bool Disabled);
