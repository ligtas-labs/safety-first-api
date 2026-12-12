using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class OrganizationController
{
    [HttpGet("details")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<IActionResult> Details(CancellationToken ct)
    {
        var organization = await Managers.Select(m => new GetOrganizationResponse(m.OrganizationId,
            m.Organization.Name,
            m.Organization.Description)).SingleOrDefaultAsync(ct);
        return organization is null ? Forbid() : Ok(organization);
    }
}

public sealed record GetOrganizationResponse(Guid Id, string Name, string Description);
