using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Data;

namespace SafetyFirst.Api.Features.Organizations;

[Authorize, ApiController, Route("api/organization/members")]
public sealed partial class OrganizationMembersController(SafetyFirstDbContext db) : ControllerBase
{
    private IQueryable<OrganizationMembership> Managers => db.CallerModeratorMembership(User);

    private IQueryable<OrganizationMembership> SchoolMembers => db.Memberships.Where(m =>
        Managers.Any(manager => manager.OrganizationId == m.OrganizationId));

    private async Task<IActionResult> SetMemberStatus(Guid userId, bool disabled, bool teacherOnly, CancellationToken ct)
    {
        if (!await Managers.AnyAsync(ct)) return Forbid();
        var changed = await UpdateMemberStatus([userId], disabled, teacherOnly, ct);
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
