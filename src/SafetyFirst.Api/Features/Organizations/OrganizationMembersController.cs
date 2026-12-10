using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Data;

namespace SafetyFirst.Api.Features.Organizations;

[Authorize, ApiController, Route("api/organization/members")]
public sealed class OrganizationMembersController(SafetyFirstDbContext db) : ControllerBase
{
    private IQueryable<OrganizationMembership> Managers => db.CallerMembership(User)
        .Where(m => m.IsManager && m.User.Role == "teacher");

    private IQueryable<OrganizationMembership> SchoolMembers => db.Memberships.Where(m =>
        Managers.Any(manager => manager.OrganizationId == m.OrganizationId));

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct,
        [FromQuery, Range(0, int.MaxValue)] int offset = 0, [FromQuery, Range(1, 50)] int limit = 10)
    {
        if (!await Managers.AnyAsync(ct)) return Forbid();
        var members = SchoolMembers.Where(m => m.User.Role == "teacher" || m.User.Role == "student");
        var total = await members.CountAsync(ct);
        var items = await members.OrderBy(m => m.User.DisplayName).ThenBy(m => m.UserId).Skip(offset).Take(limit)
            .Select(m => new
            {
                id = m.UserId, m.User.DisplayName, m.User.Email, m.User.Role, m.IsManager,
                suspended = m.SuspendedAt != null, disabled = m.User.DisabledAt != null
            }).ToListAsync(ct);
        return Ok(new { items, total, offset, limit });
    }

    [HttpPatch("{userId:guid}/status")]
    public Task<IActionResult> SetStatus(Guid userId, OrganizationStatus input, CancellationToken ct) =>
        SetMemberStatus(userId, input, false, ct);

    [HttpPatch("~/api/organization/teachers/{userId:guid}/status")]
    public Task<IActionResult> SetTeacherStatus(Guid userId, OrganizationStatus input, CancellationToken ct) =>
        SetMemberStatus(userId, input, true, ct);

    private async Task<IActionResult> SetMemberStatus(Guid userId, OrganizationStatus input, bool teacherOnly, CancellationToken ct)
    {
        if (!await Managers.AnyAsync(ct)) return Forbid();
        var members = SchoolMembers.Where(m => m.UserId == userId && !m.IsManager && m.User.DisabledAt == null
            && (m.User.Role == "teacher" || (!teacherOnly && m.User.Role == "student")));
        var now = DateTimeOffset.UtcNow;
        var changed = await members.ExecuteUpdateAsync(s => s.SetProperty(m => m.SuspendedAt,
            m => input.Disabled ? m.SuspendedAt ?? now : null), ct);
        return changed == 0 ? NotFound() : NoContent();
    }
}
