using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Classes;

public sealed partial class ClassesController
{
    [HttpPost("join")]
    [EnableRateLimiting(ApiRateLimiting.ClassJoinPolicy)]
    [ProducesResponseType<ProblemDetails>(429)]
    [EndpointSummary("Request enrollment with a class code")]
    [EndpointDescription("A valid code creates one pending request per student and class. A valid code reopens denied or revoked requests as pending. Pending or approved requests retain their status.")]
    [ProducesResponseType<JoinClassResponse>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Join(JoinClassRequest input, CancellationToken ct)
    {
        var student = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "student", ct);
        if (student is null) return Forbid();
        var digest = Digest(input.Code.Trim().ToUpperInvariant());
        var classId = await ActiveClasses().Where(c => c.OrganizationId == student.OrganizationId
            && (c.CodeExpiresAt == null || c.CodeExpiresAt > DateTimeOffset.UtcNow) && c.JoinCodeHash == digest)
            .Select(c => (Guid?)c.Id).SingleOrDefaultAsync(ct);
        if (classId is null)
        {
            ModelState.AddModelError(nameof(input.Code), "Enter a valid join code for an active class in your organization.");
            return ValidationProblem(ModelState);
        }
        var records = db.Set<Enrollment>().Where(e => e.StudentId == student.UserId && e.ClassId == classId);
        var requestedAt = DateTimeOffset.UtcNow;
        var reopened = await records.Where(e => e.Status == "denied" || e.Status == "revoked")
            .ExecuteUpdateAsync(set => set.SetProperty(e => e.Status, "pending")
                .SetProperty(e => e.RequestedAt, requestedAt)
                .SetProperty(e => e.JoinedAt, (DateTimeOffset?)null)
                .SetProperty(e => e.ApprovedById, (Guid?)null), ct);
        if (reopened == 1) return Ok(new JoinClassResponse("pending"));

        var existing = await records.Select(e => e.Status).SingleOrDefaultAsync(ct);
        if (existing is not null) return Ok(new JoinClassResponse(existing));
        db.Add(new Enrollment
        {
            ClassId = classId.Value,
            StudentId = student.UserId,
            RequestedAt = requestedAt,
            Status = "pending"
        });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Ok(new JoinClassResponse(await records.Select(e => e.Status).SingleAsync(ct)));
        }
        return Ok(new JoinClassResponse("pending"));
    }
}
