using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class OrganizationController
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        if (!User.IsSuperadmin(config)) return Forbid();
        return Ok(await db.Organizations.OrderBy(o => o.Name).ThenBy(o => o.Id)
            .Select(o => new ListOrganizationsResponse(o.Id, o.Name, o.Description, o.DisabledAt)).ToListAsync(ct));
    }
}

public sealed record ListOrganizationsResponse(Guid Id, string Name, string Description, DateTimeOffset? DisabledAt);
