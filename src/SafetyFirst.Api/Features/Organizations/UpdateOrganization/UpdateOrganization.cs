using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class OrganizationController
{
    [HttpPatch]
    [ProducesResponseType(204)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Edit(UpdateOrganizationRequest input, CancellationToken ct)
    {
        var ids = Managers.Select(m => m.OrganizationId);
        var changed = await db.Organizations.Where(o => ids.Contains(o.Id)).ExecuteUpdateAsync(s =>
            s.SetProperty(o => o.Name, input.Name.Trim()).SetProperty(o => o.Description, input.Description.Trim()), ct);
        return changed == 1 ? NoContent() : Forbid();
    }
}
