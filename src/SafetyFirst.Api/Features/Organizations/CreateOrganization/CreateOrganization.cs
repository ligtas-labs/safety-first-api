using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class OrganizationController
{
    [HttpPost]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(409)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Create(CreateOrganizationRequest input, CancellationToken ct)
    {
        if (!User.IsSuperadmin(config)) return Forbid();
        var org = new Organization { Name = input.Name.Trim(), Description = input.Description.Trim(), JoinCodePrefix = string.IsNullOrWhiteSpace(input.JoinCodePrefix) ? null : input.JoinCodePrefix.ToUpperInvariant() };
        db.Organizations.Add(org);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Conflict(); }
        return Ok(new CreateOrganizationResponse(org.Id, org.Name, org.Description));
    }
}

public sealed record CreateOrganizationResponse(Guid Id, string Name, string Description);
