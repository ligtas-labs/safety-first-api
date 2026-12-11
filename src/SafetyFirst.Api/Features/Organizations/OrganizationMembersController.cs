using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Organizations;

[Authorize, ApiController, Route("api/organization/members")]
public sealed class OrganizationMembersController(SafetyFirstDbContext db) : ControllerBase
{
    private IQueryable<OrganizationMembership> Managers => db.CallerMembership(User)
        .Where(m => m.IsManager && m.User.Role == "organization_moderator");

    private IQueryable<OrganizationMembership> SchoolMembers => db.Memberships.Where(m =>
        Managers.Any(manager => manager.OrganizationId == m.OrganizationId));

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
            .Select(m => new
            {
                id = m.UserId,
                m.User.DisplayName,
                m.User.Email,
                m.User.Role,
                m.IsManager,
                m.JoinedAt,
                suspended = m.SuspendedAt != null,
                disabled = m.User.DisabledAt != null
            }).ToListAsync(ct);
        return Ok(new { items, total, offset, limit });
    }

    [HttpPatch("{userId:guid}/status")]
    public Task<IActionResult> SetStatus(Guid userId, OrganizationStatus input, CancellationToken ct) =>
        SetMemberStatus(userId, input, false, ct);

    [HttpPatch("~/api/organization/teachers/{userId:guid}/status")]
    public Task<IActionResult> SetTeacherStatus(Guid userId, OrganizationStatus input, CancellationToken ct) =>
        SetMemberStatus(userId, input, true, ct);

    [HttpPatch("status")]
    public async Task<IActionResult> SetStatuses(MemberStatusBatch input, CancellationToken ct)
    {
        if (!await Managers.AnyAsync(ct)) return Forbid();
        var ids = input.UserIds.Distinct().ToArray();
        if (ids.Length != input.UserIds.Length || ids.Contains(Guid.Empty))
            return BadRequest("Select distinct school members.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var changed = await UpdateMemberStatus(ids, input.Disabled, false, ct);
        if (changed != ids.Length)
            return Problem(statusCode: 409, detail: "Some selected members are no longer available. No school access was changed.");

        await transaction.CommitAsync(ct);
        return NoContent();
    }

    private async Task<IActionResult> SetMemberStatus(Guid userId, OrganizationStatus input, bool teacherOnly, CancellationToken ct)
    {
        if (!await Managers.AnyAsync(ct)) return Forbid();
        var changed = await UpdateMemberStatus([userId], input.Disabled, teacherOnly, ct);
        return changed == 0 ? NotFound() : NoContent();
    }

    private Task<int> UpdateMemberStatus(Guid[] userIds, bool disabled, bool teacherOnly, CancellationToken ct)
    {
        var members = SchoolMembers.Where(m => userIds.Contains(m.UserId) && !m.IsManager && m.User.DisabledAt == null
            && (m.User.Role == "teacher" || (!teacherOnly && m.User.Role == "student")));
        var now = DateTimeOffset.UtcNow;
        return members.ExecuteUpdateAsync(s => s.SetProperty(m => m.SuspendedAt,
            m => disabled ? m.SuspendedAt ?? now : null), ct);
    }
}

public sealed record MemberStatusBatch([Required, MinLength(1), MaxLength(50)] Guid[] UserIds, bool Disabled);
