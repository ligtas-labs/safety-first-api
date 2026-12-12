using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class OrganizationMembersController
{
    [HttpPatch("status")]
    public async Task<IActionResult> SetStatuses(SetMemberStatusesRequest input, CancellationToken ct)
    {
        if (!await Managers.AnyAsync(ct)) return Forbid();
        var ids = input.UserIds.Distinct().ToArray();
        if (ids.Length != input.UserIds.Length || ids.Contains(Guid.Empty))
            return BadRequest("Select distinct school members.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var changed = await UpdateMemberStatus(ids, input.Disabled, false, ct);
        if (changed != ids.Length)
            return Problem(statusCode: 409, detail: "Some selected members are no longer available. No school access was changed.");

        await transaction.CommitAsync(ct);
        return NoContent();
    }
}

public sealed record SetMemberStatusesRequest([Required, MinLength(1), MaxLength(50)] Guid[] UserIds, bool Disabled);
