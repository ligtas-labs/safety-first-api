using System.ComponentModel.DataAnnotations;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Organizations;

[Authorize, ApiController, Route("api/organization/invitations")]
public sealed class TeacherInvitationsController(SafetyFirstDbContext db, IConfiguration config, IHttpClientFactory http, IWebHostEnvironment environment) : ControllerBase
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
    public async Task<IActionResult> Invite(InvitationAddress input, CancellationToken ct)
    {
        var manager = await db.CallerMembership(User).Where(m => m.IsManager && m.User.Role == "organization_moderator")
            .Select(m => new { m.OrganizationId, m.Organization.Name }).SingleOrDefaultAsync(ct);
        if (manager is null) return Forbid();
        return await Send(manager.OrganizationId, manager.Name, input.Email, false, ct);
    }

    [HttpPost("~/api/organization/{id:guid}/manager-invitations")]
    [EnableRateLimiting(ApiRateLimiting.TeacherInvitationPolicy)]
    public async Task<IActionResult> InviteManager(Guid id, ModeratorInvitationAddress input, CancellationToken ct)
    {
        if (!User.IsSuperadmin(config)) return Forbid();
        var school = await db.Organizations.SingleOrDefaultAsync(o => o.Id == id && o.DisabledAt == null, ct);
        if (school is null) return NotFound();
        return await Send(id, school.Name, input.Email, true, ct, input.ReplacesModeratorId);
    }

    [HttpGet("~/api/organization/manager-invitations")]
    public async Task<IActionResult> Catalog(CancellationToken ct,
        [FromQuery, Range(0, int.MaxValue)] int offset = 0,
        [FromQuery, Range(1, 50)] int limit = 10,
        [FromQuery, StringLength(FieldLengths.Search)] string? search = null,
        [FromQuery, RegularExpression("^(pending|accepted|expired|revoked)$")] string? status = null)
    {
        if (!User.IsSuperadmin(config)) return Forbid();
        var now = DateTimeOffset.UtcNow;
        var invitations = db.TeacherInvitations.Where(i => i.IsManager);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            invitations = invitations.Where(i => i.Email.ToLower().Contains(term)
                || i.Organization.Name.ToLower().Contains(term));
        }
        invitations = status switch
        {
            "accepted" => invitations.Where(i => i.AcceptedAt != null),
            "revoked" => invitations.Where(i => i.AcceptedAt == null && i.RevokedAt != null),
            "expired" => invitations.Where(i => i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt <= now),
            "pending" => invitations.Where(i => i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now),
            _ => invitations
        };
        var total = await invitations.CountAsync(ct);
        var items = await invitations.OrderByDescending(i => i.SentAt).ThenBy(i => i.Id)
            .Skip(offset).Take(limit).Select(i => new
            {
                i.Id,
                i.Email,
                i.SentAt,
                i.ExpiresAt,
                i.OrganizationId,
                i.ReplacesModeratorId,
                organizationName = i.Organization.Name,
                organizationDisabled = i.Organization.DisabledAt != null,
                deliveryFailed = i.DeliveryFailedAt != null,
                status = i.AcceptedAt != null ? "accepted" : i.RevokedAt != null ? "revoked"
                    : i.ExpiresAt <= now ? "expired" : "pending"
            }).ToListAsync(ct);
        return Ok(new { items, total, offset, limit });
    }

    [HttpGet("~/api/organization/{id:guid}/manager-invitations")]
    public async Task<IActionResult> ListManagers(Guid id, CancellationToken ct)
    {
        if (!User.IsSuperadmin(config)) return Forbid();
        var now = DateTimeOffset.UtcNow;
        return Ok(await db.TeacherInvitations.Where(i => i.OrganizationId == id && i.IsManager)
            .OrderByDescending(i => i.SentAt).Select(i => new
            {
                i.Id,
                i.Email,
                i.SentAt,
                i.ExpiresAt,
                i.ReplacesModeratorId,
                deliveryFailed = i.DeliveryFailedAt != null,
                status = i.AcceptedAt != null ? "accepted" : i.RevokedAt != null ? "revoked"
                    : i.ExpiresAt <= now ? "expired" : "pending"
            }).ToListAsync(ct));
    }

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

    private async Task<IActionResult> Send(Guid organizationId, string organizationName, string email,
        bool isManager, CancellationToken ct, Guid? replacesModeratorId = null)
    {
        var key = config["RESEND_API_KEY"];
        var from = config["RESEND_FROM_EMAIL"];
        if (!MailAddress.TryCreate(from, out _))
            return Problem(statusCode: 503, detail: "Invitation email is unavailable. Configure the sender as an email address on a verified Resend domain.");
        if (string.IsNullOrWhiteSpace(key)
            || !Uri.TryCreate(config["WebOrigin"], UriKind.Absolute, out var origin) || (origin.Scheme != Uri.UriSchemeHttps
                && !(environment.IsDevelopment() && origin.Scheme == Uri.UriSchemeHttp && origin.IsLoopback)))
            return Problem(statusCode: 503, detail: "Invitation email is unavailable because the mail service or invitation URL is not configured.");
        var normalizedEmail = email.Trim().ToLowerInvariant();
        if (!SchoolEmail.IsRecipientAddress(normalizedEmail))
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                [nameof(InvitationAddress.Email)] = ["Enter a valid email address."]
            }));

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var invitation = new TeacherInvitation
        {
            OrganizationId = organizationId,
            IsManager = isManager,
            ReplacesModeratorId = replacesModeratorId,
            Email = normalizedEmail,
            TokenHash = Hash(token),
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(3)
        };
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Lock the school while replacing invitations or accepting membership.
        var active = await db.Organizations.Where(o => o.Id == organizationId && o.DisabledAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.Name, o => o.Name), ct);
        if (active == 0) return NotFound();
        if (isManager)
        {
            var moderators = await CurrentModerators(organizationId).ToListAsync(ct);
            if (!MatchesModerator(moderators, replacesModeratorId))
                return Problem(statusCode: 409, detail: "The assigned moderator has changed. Refresh the organization list and try again.");
            if (moderators.Any(m => m.User.Email.ToLowerInvariant() == normalizedEmail))
                return Problem(statusCode: 409, detail: "Enter a different email for the incoming moderator.");
            if (await db.Memberships.AnyAsync(m => m.User.Email.ToLower() == normalizedEmail
                && (m.OrganizationId != organizationId || m.SuspendedAt != null
                    || m.User.DisabledAt != null || m.User.Role != "teacher"), ct))
                return Problem(statusCode: 409, detail: "This account is not eligible to become a moderator for this organization.");
        }
        else if (await db.Memberships.AnyAsync(m => m.OrganizationId == organizationId
            && m.User.Email.ToLower() == normalizedEmail, ct))
            return Problem(statusCode: 409, detail: "This email already belongs to a member of this organization.");

        var now = DateTimeOffset.UtcNow;
        await db.TeacherInvitations.Where(i => i.IsManager == isManager && i.OrganizationId == organizationId
            && (isManager || i.Email.ToLower() == normalizedEmail) && i.AcceptedAt == null && i.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(i => i.RevokedAt, now), ct);
        db.Add(invitation);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        var link = new Uri(origin, "/invite#token=" + token);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.Add("Idempotency-Key", invitation.Id.ToString());
        var school = System.Net.WebUtility.HtmlEncode(organizationName);
        var role = isManager ? "Organization Moderator" : "Teacher";
        var inviteUrl = System.Net.WebUtility.HtmlEncode(link.AbsoluteUri);
        var subject = $"Safety First {role} invitation";
        var templateId = config["RESEND_INVITATION_TEMPLATE_ID"]?.Trim();
        request.Content = string.IsNullOrEmpty(templateId) ? JsonContent.Create(new
        {
            from,
            to = new[] { invitation.Email },
            subject,
            text = $"You have been invited to join {organizationName} as a {role}. Set up or sign in with this email address and accept within three days: {link}",
            attachments = new[] { SchoolEmail.InlineLogo },
            html = $"""
                <div style="max-width:560px;margin:auto;font-family:Arial,sans-serif;color:#171d27">
                  {SchoolEmail.InlineHeader()}
                  <div style="padding:20px;border:1px solid #e4e7eb">
                    <h1 style="font-size:24px">Join {school} as a {role}</h1>
                    <p>Set up or sign in with the email address that received this invitation. The link expires in three days.</p>
                    <a href="{inviteUrl}" style="display:inline-block;background:#1745ce;color:white;padding:12px 18px;text-decoration:none">Accept invitation</a>
                  </div>
                </div>
                """
        }) : JsonContent.Create(new
        {
            from,
            to = new[] { invitation.Email },
            subject,
            attachments = new[] { SchoolEmail.InlineLogo },
            template = new
            {
                id = templateId,
                variables = new Dictionary<string, string>
                {
                    ["ORGANIZATION_NAME"] = school,
                    ["INVITATION_ROLE"] = role,
                    ["INVITATION_URL"] = link.AbsoluteUri
                }
            }
        });
        try
        {
            using var client = http.CreateClient();
            using var delivery = await client.SendAsync(request, ct);
            if (!delivery.IsSuccessStatusCode) return await MarkDeliveryFailed(invitation, ct);
        }
        catch (HttpRequestException) { return await MarkDeliveryFailed(invitation, ct); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return await MarkDeliveryFailed(invitation, ct); }
        return Accepted();
    }

    private async Task<IActionResult> MarkDeliveryFailed(TeacherInvitation invitation, CancellationToken ct)
    {
        invitation.DeliveryFailedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Problem(statusCode: 503, detail: "The email provider could not deliver the invitation. Try sending it again.");
    }

    [AllowAnonymous]
    [HttpPost("preview")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Preview(InvitationCode input, CancellationToken ct)
    {
        var digest = Hash(input.Token);
        var now = DateTimeOffset.UtcNow;
        var preview = await db.TeacherInvitations.AsNoTracking()
            .Where(i => i.TokenHash == digest && i.Organization.DisabledAt == null && i.RevokedAt == null
                && i.ExpiresAt > now && i.DeliveryFailedAt == null)
            .Select(i => new
            {
                i.Email,
                OrganizationName = i.Organization.Name,
                Role = i.IsManager ? "Organization Moderator" : "Teacher",
                Accepted = i.AcceptedAt != null
            })
            .SingleOrDefaultAsync(ct);
        return preview is null ? NotFound() : Ok(preview);
    }

    [HttpPost("accept")]
    [ProducesResponseType(204)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(409)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Accept(InvitationCode input, CancellationToken ct)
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

    private IQueryable<OrganizationMembership> CurrentModerators(Guid organizationId) =>
        db.Memberships.Include(m => m.User).Where(m => m.OrganizationId == organizationId && m.IsManager);

    private static bool MatchesModerator(List<OrganizationMembership> moderators, Guid? expectedId) =>
        expectedId is null ? moderators.Count == 0 : moderators.Count == 1 && moderators[0].UserId == expectedId;

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

public sealed record InvitationAddress([Required, EmailAddress, StringLength(FieldLengths.Email)] string Email);
public sealed record ModeratorInvitationAddress([Required, EmailAddress, StringLength(FieldLengths.Email)] string Email, Guid? ReplacesModeratorId);
public sealed record InvitationCode([Required, StringLength(64, MinimumLength = 64)] string Token);
