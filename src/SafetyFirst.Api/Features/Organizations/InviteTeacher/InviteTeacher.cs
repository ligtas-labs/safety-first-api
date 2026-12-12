using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class TeacherInvitationsController
{
    [HttpPost]
    [EnableRateLimiting(ApiRateLimiting.TeacherInvitationPolicy)]
    [ProducesResponseType<ProblemDetails>(429)]
    [ProducesResponseType(202)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(415)]
    [ProducesResponseType(503)]
    public async Task<IActionResult> Invite(InviteTeacherRequest input, CancellationToken ct)
    {
        var manager = await db.CallerModeratorMembership(User)
            .Select(m => new { m.OrganizationId, m.Organization.Name }).SingleOrDefaultAsync(ct);
        if (manager is null) return Forbid();
        return await Send(manager.OrganizationId, manager.Name, input.Email, false, ct);
    }
}

public sealed record InviteTeacherRequest([Required, EmailAddress, StringLength(FieldLengths.Email)] string Email);
