using System.Net.Http.Headers;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Data;

namespace SafetyFirst.Api.Features.Organizations;

[Authorize, ApiController, Route("api/organization/invitations")]
public sealed partial class TeacherInvitationsController(SafetyFirstDbContext db, IConfiguration config, IHttpClientFactory http, IWebHostEnvironment environment) : ControllerBase
{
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
                [nameof(TeacherInvitation.Email)] = ["Enter a valid email address."]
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

    private IQueryable<OrganizationMembership> CurrentModerators(Guid organizationId) =>
        db.Memberships.Include(m => m.User).Where(m => m.OrganizationId == organizationId && m.IsManager);

    private static bool MatchesModerator(List<OrganizationMembership> moderators, Guid? expectedId) =>
        expectedId is null ? moderators.Count == 0 : moderators.Count == 1 && moderators[0].UserId == expectedId;

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
