using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class OrganizationController
{
    [HttpPatch("{id:guid}/status")]
    public async Task<IActionResult> SetStatus(Guid id, SetOrganizationStatusRequest input, CancellationToken ct)
    {
        if (!User.IsSuperadmin(config)) return Forbid();
        var now = DateTimeOffset.UtcNow;
        var changed = await db.Organizations.Where(o => o.Id == id).ExecuteUpdateAsync(
            update => update.SetProperty(o => o.DisabledAt, o => input.Disabled ? o.DisabledAt ?? now : null), ct);
        return changed == 0 ? NotFound() : NoContent();
    }
}

public sealed record SetOrganizationStatusRequest(bool Disabled);
