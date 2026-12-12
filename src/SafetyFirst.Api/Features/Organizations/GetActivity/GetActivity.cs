using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class OrganizationController
{
    [HttpGet("activity")]
    public async Task<IActionResult> Activity(CancellationToken ct)
    {
        var organizationIds = Managers.Select(m => m.OrganizationId);
        var now = DateTimeOffset.UtcNow;
        var pendingEmails = db.TeacherInvitations.Where(i => organizationIds.Contains(i.OrganizationId)
            && !i.IsManager && i.AcceptedAt == null && i.RevokedAt == null
            && i.DeliveryFailedAt == null && i.ExpiresAt > now
            && !db.Memberships.Any(m => m.OrganizationId == i.OrganizationId
                && m.User.Email.ToLower() == i.Email.ToLower()))
            .Select(i => i.Email.ToLower()).Distinct();
        var activity = await db.Organizations.Where(o => organizationIds.Contains(o.Id))
            .Select(o => new
            {
                pendingRequests = db.TeacherJoinRequests.Count(r => r.OrganizationId == o.Id
                    && r.Status == "pending" && r.User.DisabledAt == null
                    && !db.Memberships.Any(m => m.UserId == r.UserId)),
                pendingInvitations = pendingEmails.Count(),
                activeTeachers = db.Memberships.Count(m => m.OrganizationId == o.Id
                    && !m.IsManager && m.User.Role == "teacher" && m.SuspendedAt == null && m.User.DisabledAt == null),
                activeStudents = db.Memberships.Count(m => m.OrganizationId == o.Id
                    && m.User.Role == "student" && m.SuspendedAt == null && m.User.DisabledAt == null)
            }).SingleOrDefaultAsync(ct);
        if (activity is null) return Forbid();
        return Ok(new GetActivityResponse(
            activity.pendingRequests,
            activity.pendingInvitations,
            activity.activeTeachers,
            activity.activeStudents,
            await pendingEmails.OrderBy(email => email).Take(10).ToArrayAsync(ct)));
    }
}

public sealed record GetActivityResponse(int PendingRequests, int PendingInvitations, int ActiveTeachers, int ActiveStudents, string[] PendingInvitationEmails);
