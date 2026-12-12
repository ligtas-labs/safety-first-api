using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Identity;

public sealed partial class AccountController
{
    [HttpGet]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<IActionResult> Current(CancellationToken ct)
    {
        if (!Verified) return Forbid();
        if (User.IsSuperadmin(config)) return Ok(new AccountStatusResponse("platformAdmin"));
        var user = await Caller.SingleOrDefaultAsync(ct);
        if (user is null) return Ok(new AccountStatusResponse("needsOnboarding"));
        if (user.DisabledAt.HasValue) return Forbid();
        var membership = await db.Memberships.Where(x => x.UserId == user.Id)
            .Select(x => new AccountOrganization(x.OrganizationId, x.Organization.Name, x.IsManager, x.Organization.DisabledAt, x.SuspendedAt)).SingleOrDefaultAsync(ct);
        return Ok(new GetAccountResponse(
            membership is null ? "needsOrganization" : membership.DisabledAt != null ? "schoolDisabled" : membership.SuspendedAt != null ? user.Role == "student" ? "studentSuspended" : "teacherSuspended" : "active",
            user.Id,
            user.DisplayName,
            user.Email,
            user.Role,
            membership));
    }
}

public sealed record AccountStatusResponse(string Status);
public sealed record AccountOrganization(Guid Id, string Name, bool IsManager, DateTimeOffset? DisabledAt, DateTimeOffset? SuspendedAt);
public sealed record GetAccountResponse(string Status, Guid Id, string DisplayName, string Email, string Role, AccountOrganization? Organization);
