using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class TeacherInvitationsController
{
    [HttpGet("~/api/organization/{id:guid}/manager-invitations")]
    public async Task<IActionResult> ListManagers(Guid id, CancellationToken ct)
    {
        if (!User.IsSuperadmin(config)) return Forbid();
        var now = DateTimeOffset.UtcNow;
        return Ok(await db.TeacherInvitations.Where(i => i.OrganizationId == id && i.IsManager)
            .OrderByDescending(i => i.SentAt).Select(i => new ListModeratorInvitationsResponse(i.Id,
                i.Email,
                i.SentAt,
                i.ExpiresAt,
                i.ReplacesModeratorId,
                i.DeliveryFailedAt != null,
                i.AcceptedAt != null ? "accepted" : i.RevokedAt != null ? "revoked"
                    : i.ExpiresAt <= now ? "expired" : "pending")).ToListAsync(ct));
    }
}

public sealed record ListModeratorInvitationsResponse(
    Guid Id,
    string Email,
    DateTimeOffset SentAt,
    DateTimeOffset ExpiresAt,
    Guid? ReplacesModeratorId,
    bool DeliveryFailed,
    string Status);
