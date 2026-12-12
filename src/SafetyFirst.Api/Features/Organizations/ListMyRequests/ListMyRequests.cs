using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class TeacherRequestsController
{
    [HttpGet("mine")]
    public async Task<IActionResult> Mine(CancellationToken ct)
    {
        var users = db.ActiveCaller(User).Where(u => u.Role == "teacher").Select(u => u.Id);
        return Ok(await db.TeacherJoinRequests.Where(r => users.Contains(r.UserId))
            .OrderByDescending(r => r.RequestedAt).ThenBy(r => r.OrganizationId).Select(r => new ListMyRequestsResponse(r.OrganizationId, r.Organization.Name, r.Status, r.RequestedAt)).ToListAsync(ct));
    }
}

public sealed record ListMyRequestsResponse(Guid OrganizationId, string Name, string Status, DateTimeOffset RequestedAt);
