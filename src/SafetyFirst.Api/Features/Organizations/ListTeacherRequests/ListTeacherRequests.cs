using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class TeacherRequestsController
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var manager = await Managers.SingleOrDefaultAsync(ct);
        if (manager is null) return Forbid();
        return Ok(await db.TeacherJoinRequests.Where(r => r.OrganizationId == manager.OrganizationId)
            .OrderByDescending(r => r.RequestedAt).ThenBy(r => r.UserId).Select(r => new ListTeacherRequestsResponse(r.UserId, r.User.DisplayName, r.User.Email, r.Status, r.RequestedAt)).ToListAsync(ct));
    }
}

public sealed record ListTeacherRequestsResponse(Guid UserId, string DisplayName, string Email, string Status, DateTimeOffset RequestedAt);
