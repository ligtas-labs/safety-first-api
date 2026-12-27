using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Features.Identity;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class TeacherRequestsController
{
    [HttpPost]
    public async Task<IActionResult> RequestAccess(RequestMembershipRequest input, CancellationToken ct)
    {
        var subject = User.FindFirst("sub")?.Value;
        var email = User.FindFirst("email")?.Value;
        if (User.IsSuperadmin(config) || string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(email)
            || !bool.TryParse(User.FindFirst("emailVerified")?.Value, out var verified) || !verified
            || !await db.Organizations.AnyAsync(o => o.Id == input.OrganizationId && o.DisabledAt == null, ct))
            return Forbid();

        var user = await db.Set<UserAccount>().SingleOrDefaultAsync(u => u.NeonAuthSubject == subject, ct);
        if (user is not null && (user.Role != "teacher" || user.DisabledAt != null
            || await db.Memberships.AnyAsync(m => m.UserId == user.Id, ct))) return Forbid();
        if (user is null)
        {
            user = new UserAccount
            {
                Id = Guid.NewGuid(),
                NeonAuthSubject = subject,
                Email = email,
                Role = "teacher",
                DisplayName = email.Split('@')[0]
            };
            db.Add(user);
        }
        var request = await db.TeacherJoinRequests.FindAsync([input.OrganizationId, user.Id], ct);
        if (request?.Status == "declined")
            return Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "This request was declined. Contact your organization moderator.");
        if (request is not null) return Ok();
        db.TeacherJoinRequests.Add(new TeacherJoinRequest { OrganizationId = input.OrganizationId, UserId = user.Id });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex)) { return Conflict(); }
        var recipients = await db.Memberships.Where(m => m.OrganizationId == input.OrganizationId && m.IsManager
                && m.SuspendedAt == null && m.User.DisabledAt == null && m.User.Role == "organization_moderator")
            .OrderBy(m => m.UserId).Select(m => m.User.Email).ToArrayAsync(ct);
        foreach (var recipient in recipients)
            await Notify(recipient, input.OrganizationId, user.Id, "teacher-join-request", ct);
        return Accepted();
    }

    private static bool IsUniqueViolation(DbUpdateException error) =>
        error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
