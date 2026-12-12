using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class TeacherRequestsController
{
    [HttpPatch("{userId:guid}")]
    public async Task<IActionResult> Decide(Guid userId, DecideTeacherAccessRequest input, CancellationToken ct)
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
        if (request.User.DisabledAt is null)
            await Notify(request.User.Email, manager.OrganizationId, userId, $"teacher-request-{decision}",
                input.Approved ? "Teacher access approved" : "Teacher access request update", ct);
        return NoContent();
    }
}
