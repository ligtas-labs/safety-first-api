using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Classes;

public sealed partial class ClassesController
{
    [HttpPost("{classId:guid}/join-code")]
    [EndpointSummary("Issue or replace a class join code")]
    [EndpointDescription("Only the owning teacher can manage the code. Set replace=true to invalidate the current code. A code is usable while the class is active and any stored expiration has not passed.")]
    [ProducesResponseType<ClassJoinCode>(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> InitializeCode(Guid classId, [FromQuery] bool replace, CancellationToken ct)
    {
        var teacher = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher" && !m.IsManager, ct);
        if (teacher is null) return Forbid();

        var ownClass = ActiveClasses().Where(c => c.Id == classId && c.TeacherId == teacher.UserId
            && c.OrganizationId == teacher.OrganizationId);
        var target = await ownClass.Select(c => new { c.StartsOn }).SingleOrDefaultAsync(ct);
        if (target is null) return NotFound();
        var code = await NewJoinCode(teacher.OrganizationId, target.StartsOn, ct);
        var hash = Digest(code);
        var now = DateTimeOffset.UtcNow;
        await ownClass.Where(c => replace || c.JoinCode == null || c.CodeExpiresAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.JoinCodeHash, hash)
                .SetProperty(c => c.JoinCode, code).SetProperty(c => c.CodeExpiresAt, (DateTimeOffset?)null), ct);
        var result = await ownClass.Select(c => new ClassJoinCode(c.Id, c.JoinCode, c.CodeExpiresAt)).SingleOrDefaultAsync(ct);
        return result is null ? NotFound() : Ok(result);
    }
}

public sealed record ClassJoinCode(Guid Id, string? JoinCode, DateTimeOffset? CodeExpiresAt);
