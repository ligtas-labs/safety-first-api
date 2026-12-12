using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class TeacherInvitationsController
{
    [HttpPost("accept")]
    [ProducesResponseType(204)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(409)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Accept(AcceptInvitationRequest input, CancellationToken ct)
    {
        if (User.IsSuperadmin(config)) return Forbid();
        var subject = User.FindFirst("sub")?.Value;
        if (string.IsNullOrWhiteSpace(subject) || !bool.TryParse(User.FindFirst("emailVerified")?.Value, out var verified) || !verified) return Forbid();
        var email = User.FindFirst("email")?.Value;
        var digest = Hash(input.Token);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var active = await db.Organizations.Where(o => o.DisabledAt == null
            && db.TeacherInvitations.Any(i => i.OrganizationId == o.Id && i.TokenHash == digest))
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.Name, o => o.Name), ct);
        if (active == 0) return BadRequest();
        var invitation = await db.TeacherInvitations.SingleOrDefaultAsync(i => i.TokenHash == digest, ct);
        if (invitation is null || !string.Equals(invitation.Email, email, StringComparison.OrdinalIgnoreCase))
            return BadRequest();
        var teacher = await db.Set<SafetyFirst.Api.Features.Identity.UserAccount>()
            .SingleOrDefaultAsync(u => u.NeonAuthSubject == subject, ct);
        if (teacher is not null && (teacher.DisabledAt != null
            || teacher.Role != "teacher" && (teacher.Role != "organization_moderator" || !invitation.IsManager)))
            return Forbid();
        if (teacher is null)
        {
            teacher = new SafetyFirst.Api.Features.Identity.UserAccount
            {
                Id = Guid.NewGuid(),
                NeonAuthSubject = subject,
                Email = invitation.Email,
                Role = invitation.IsManager ? "organization_moderator" : "teacher",
                DisplayName = invitation.Email.Split('@')[0]
            };
            db.Add(teacher);
        }
        var existing = await db.Memberships.SingleOrDefaultAsync(m => m.UserId == teacher.Id, ct);
        if (invitation.AcceptedAt.HasValue)
            return existing?.OrganizationId == invitation.OrganizationId
                && (!invitation.IsManager || existing.IsManager) ? NoContent() : Conflict();
        if (invitation.RevokedAt != null || invitation.DeliveryFailedAt != null || invitation.ExpiresAt <= DateTimeOffset.UtcNow) return BadRequest();
        if (existing is not null && existing.OrganizationId != invitation.OrganizationId) return Conflict();
        if (existing is null)
            db.Memberships.Add(new OrganizationMembership { UserId = teacher.Id, OrganizationId = invitation.OrganizationId, IsManager = invitation.IsManager });
        if (invitation.IsManager)
        {
            if (existing?.SuspendedAt != null) return Forbid();
            var moderators = await CurrentModerators(invitation.OrganizationId).ToListAsync(ct);
            if (!MatchesModerator(moderators, invitation.ReplacesModeratorId))
                return Problem(statusCode: 409, detail: "The assigned moderator changed. Request a new invitation.");
            if (invitation.ReplacesModeratorId is not null)
            {
                var outgoing = moderators[0];
                if (outgoing.UserId == teacher.Id) return Conflict();
                outgoing.IsManager = false;
                outgoing.User.Role = "teacher";
            }

            teacher.Role = "organization_moderator";
            if (existing is not null) existing.IsManager = true;
        }
        var now = DateTimeOffset.UtcNow;
        await db.TeacherInvitations.Where(i => i.Id != invitation.Id && i.OrganizationId == invitation.OrganizationId
            && i.IsManager == invitation.IsManager && i.AcceptedAt == null && i.RevokedAt == null
            && (invitation.IsManager || i.Email.ToLower() == invitation.Email))
            .ExecuteUpdateAsync(setters => setters.SetProperty(i => i.RevokedAt, now), ct);
        invitation.AcceptedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict();
        }
        await transaction.CommitAsync(ct);
        return NoContent();
    }
}
