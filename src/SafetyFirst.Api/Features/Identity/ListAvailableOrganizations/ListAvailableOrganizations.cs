using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Identity;

public sealed partial class AccountController
{
    [HttpGet("organizations")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<IActionResult> Organizations(CancellationToken ct)
    {
        if (!Verified || await Caller.AnyAsync(u => u.DisabledAt != null, ct)) return Forbid();
        return Ok(await db.Organizations.Where(x => x.DisabledAt == null).OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Select(x => new AvailableOrganizationResponse(x.Id, x.Name, x.Description)).ToListAsync(ct));
    }
}

public sealed record AvailableOrganizationResponse(Guid Id, string Name, string Description);
