using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class TeacherInvitationsController
{
    [HttpDelete("~/api/organization/{id:guid}/manager-invitations/{invitationId:guid}")]
    public async Task<IActionResult> RevokeManager(Guid id, Guid invitationId, CancellationToken ct)
    {
        if (!User.IsSuperadmin(config)) return Forbid();
        var now = DateTimeOffset.UtcNow;
        var changed = await db.TeacherInvitations.Where(i => i.Id == invitationId
            && i.IsManager && i.OrganizationId == id && i.AcceptedAt == null && i.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.RevokedAt, now), ct);
        return changed == 0 ? NotFound() : NoContent();
    }
}
