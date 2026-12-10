using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Identity;

namespace SafetyFirst.Api.Features.Organizations;

[Authorize, ApiController, Route("api/organization/teacher-requests")]
public sealed class TeacherRequestsController(SafetyFirstDbContext db, IHttpClientFactory http, IConfiguration config, ILogger<TeacherRequestsController> logger) : ControllerBase
{
    private IQueryable<OrganizationMembership> Managers => db.CallerMembership(User)
        .Where(m => m.IsManager && m.User.Role == "teacher");

    [HttpGet("mine")]
    public async Task<IActionResult> Mine(CancellationToken ct)
    {
        var users = db.ActiveCaller(User).Where(u => u.Role == "teacher").Select(u => u.Id);
        return Ok(await db.TeacherJoinRequests.Where(r => users.Contains(r.UserId))
            .Select(r => new { r.OrganizationId, name = r.Organization.Name, r.Status }).ToListAsync(ct));
    }

    [HttpPost]
    public async Task<IActionResult> RequestAccess(JoinSchool input, CancellationToken ct)
    {
        var subject = User.FindFirst("sub")?.Value;
        var email = User.FindFirst("email")?.Value;
        if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(email)
            || !bool.TryParse(User.FindFirst("emailVerified")?.Value, out var verified) || !verified
            || !await db.Organizations.AnyAsync(o => o.Id == input.OrganizationId && o.DisabledAt == null, ct))
            return Forbid();

        var user = await db.Set<UserAccount>().SingleOrDefaultAsync(u => u.NeonAuthSubject == subject, ct);
        if (user is not null && (user.Role != "teacher" || user.DisabledAt != null
            || await db.Memberships.AnyAsync(m => m.UserId == user.Id, ct))) return Forbid();
        if (user is null)
        {
            user = new UserAccount { Id = Guid.NewGuid(), NeonAuthSubject = subject, Email = email,
                Role = "teacher", DisplayName = email.Split('@')[0] };
            db.Add(user);
        }
        var request = await db.TeacherJoinRequests.FindAsync([input.OrganizationId, user.Id], ct);
        if (request is not null) return Ok();
        db.TeacherJoinRequests.Add(new TeacherJoinRequest { OrganizationId = input.OrganizationId, UserId = user.Id });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex)) { return Conflict(); }
        var recipients = await db.Memberships.Where(m => m.OrganizationId == input.OrganizationId && m.IsManager
                && m.SuspendedAt == null && m.User.DisabledAt == null && m.User.Role == "teacher")
            .OrderBy(m => m.UserId).Select(m => m.User.Email).ToArrayAsync(ct);
        await SchoolEmail.NotifyRequest(http, config, recipients, input.OrganizationId, user.Id, logger, ct);
        return Accepted();
    }

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var manager = await Managers.SingleOrDefaultAsync(ct);
        if (manager is null) return Forbid();
        return Ok(await db.TeacherJoinRequests.Where(r => r.OrganizationId == manager.OrganizationId)
            .Select(r => new { r.UserId, r.User.DisplayName, r.User.Email, r.Status }).ToListAsync(ct));
    }

    [HttpPatch("{userId:guid}")]
    public async Task<IActionResult> Decide(Guid userId, TeacherDecision input, CancellationToken ct)
    {
        var manager = await Managers.SingleOrDefaultAsync(ct);
        if (manager is null) return Forbid();
        var request = await db.TeacherJoinRequests.Include(r => r.User)
            .SingleOrDefaultAsync(r => r.UserId == userId && r.OrganizationId == manager.OrganizationId, ct);
        if (request is null) return NotFound();
        var decision = input.Approved ? "approved" : "declined";
        if (request.Status != "pending") return request.Status == decision ? NoContent() : Conflict();
        if (input.Approved)
        {
            if (request.User.DisabledAt != null || request.User.Role != "teacher") return Conflict();
            var membership = await db.Memberships.FindAsync([userId], ct);
            if (membership is not null && membership.OrganizationId != manager.OrganizationId) return Conflict();
            if (membership is null)
                db.Memberships.Add(new OrganizationMembership { UserId = userId, OrganizationId = manager.OrganizationId });
        }
        request.Status = decision;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex)) { return Conflict(); }
        return NoContent();
    }

    [HttpPatch("~/api/organization/teachers/{userId:guid}/status")]
    public async Task<IActionResult> Suspend(Guid userId, OrganizationStatus input, CancellationToken ct)
    {
        var manager = await Managers.SingleOrDefaultAsync(ct);
        if (manager is null) return Forbid();
        var now = DateTimeOffset.UtcNow;
        var changed = await db.Memberships.Where(m => m.UserId == userId && m.OrganizationId == manager.OrganizationId
                && !m.IsManager && m.User.Role == "teacher")
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.SuspendedAt, m => input.Disabled ? m.SuspendedAt ?? now : null), ct);
        return changed == 0 ? NotFound() : NoContent();
    }

    private static bool IsUniqueViolation(DbUpdateException error) =>
        error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}

public sealed record JoinSchool(Guid OrganizationId);
public sealed record TeacherDecision(bool Approved);
