using System.ComponentModel.DataAnnotations;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Data;

namespace SafetyFirst.Api.Features.Organizations;

[Authorize, ApiController, Route("api/organization/invitations")]
public sealed class TeacherInvitationsController(SafetyFirstDbContext db, IConfiguration config, IHttpClientFactory http) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Invite(InvitationAddress input, CancellationToken ct)
    {
        var manager = await db.CallerMembership(User).Where(m => m.IsManager && m.User.Role == "teacher")
            .Select(m => new { m.OrganizationId, m.Organization.Name }).SingleOrDefaultAsync(ct);
        if (manager is null) return Forbid();
        var key = config["RESEND_API_KEY"];
        var from = config["RESEND_FROM_EMAIL"];
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(from)
            || !Uri.TryCreate(config["WebOrigin"], UriKind.Absolute, out var origin) || origin.Scheme != "https")
            return StatusCode(503);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var invitation = new TeacherInvitation { OrganizationId = manager.OrganizationId,
            Email = input.Email.Trim().ToLowerInvariant(), TokenHash = Hash(token), ExpiresAt = DateTimeOffset.UtcNow.AddDays(3) };
        db.Add(invitation);
        await db.SaveChangesAsync(ct);
        var link = new Uri(origin, "/invite#token=" + token);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.Add("Idempotency-Key", invitation.Id.ToString());
        request.Content = JsonContent.Create(new { from, to = new[] { invitation.Email },
            subject = "Safety First teacher invitation",
            text = $"You have been invited to join {manager.Name} as a teacher. Sign in with this email address and accept within three days: {link}" });
        try
        {
            using var client = http.CreateClient();
            using var delivery = await client.SendAsync(request, ct);
            if (!delivery.IsSuccessStatusCode) return StatusCode(503);
        }
        catch (HttpRequestException) { return StatusCode(503); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return StatusCode(503); }
        return Accepted();
    }

    [HttpPost("accept")]
    public async Task<IActionResult> Accept(InvitationCode input, CancellationToken ct)
    {
        var teacher = await db.ActiveCaller(User).SingleOrDefaultAsync(u => u.Role == "teacher", ct);
        if (teacher is null) return Forbid();
        var email = User.FindFirst("email")?.Value;
        var digest = Hash(input.Token);
        var invitation = await db.TeacherInvitations.SingleOrDefaultAsync(i => i.TokenHash == digest, ct);
        if (invitation is null || !string.Equals(invitation.Email, email, StringComparison.OrdinalIgnoreCase))
            return BadRequest();
        var existing = await db.Memberships.SingleOrDefaultAsync(m => m.UserId == teacher.Id, ct);
        if (invitation.AcceptedAt.HasValue)
            return existing?.OrganizationId == invitation.OrganizationId ? NoContent() : Conflict();
        if (invitation.ExpiresAt <= DateTimeOffset.UtcNow) return BadRequest();
        if (existing is not null && existing.OrganizationId != invitation.OrganizationId) return Conflict();
        if (existing is null)
            db.Memberships.Add(new OrganizationMembership { UserId = teacher.Id, OrganizationId = invitation.OrganizationId });
        invitation.AcceptedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            if (await db.TeacherInvitations.AnyAsync(i => i.Id == invitation.Id && i.AcceptedAt != null, ct)
                && await db.Memberships.AnyAsync(m => m.UserId == teacher.Id && m.OrganizationId == invitation.OrganizationId, ct))
                return NoContent();
            return Conflict();
        }
        return NoContent();
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

public sealed record InvitationAddress([Required, EmailAddress, StringLength(254)] string Email);
public sealed record InvitationCode([Required, StringLength(64, MinimumLength = 64)] string Token);
