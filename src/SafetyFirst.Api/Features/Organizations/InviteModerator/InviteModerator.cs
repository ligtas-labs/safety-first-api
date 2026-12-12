using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class TeacherInvitationsController
{
    [HttpPost("~/api/organization/{id:guid}/manager-invitations")]
    [EnableRateLimiting(ApiRateLimiting.TeacherInvitationPolicy)]
    public async Task<IActionResult> InviteManager(Guid id, InviteModeratorRequest input, CancellationToken ct)
    {
        if (!User.IsSuperadmin(config)) return Forbid();
        var school = await db.Organizations.SingleOrDefaultAsync(o => o.Id == id && o.DisabledAt == null, ct);
        if (school is null) return NotFound();
        return await Send(id, school.Name, input.Email, true, ct, input.ReplacesModeratorId);
    }
}

public sealed record InviteModeratorRequest([Required, EmailAddress, StringLength(FieldLengths.Email)] string Email, Guid? ReplacesModeratorId);
