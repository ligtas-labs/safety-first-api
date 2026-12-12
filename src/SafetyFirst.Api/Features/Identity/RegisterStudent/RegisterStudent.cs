using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Features.Organizations;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Identity;

public sealed partial class AccountController
{
    [HttpPost("student")]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(409)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Register(RegisterStudentRequest input, CancellationToken ct)
    {
        var email = User.FindFirst("email")?.Value;
        if (!Verified || User.IsSuperadmin(config) || string.IsNullOrWhiteSpace(email)) return Forbid();
        if (!await db.Organizations.AnyAsync(x => x.Id == input.OrganizationId && x.DisabledAt == null, ct)) return BadRequest();
        var user = await Caller.SingleOrDefaultAsync(ct);
        if (user is { DisabledAt: not null } || user is not null && user.Role != "student") return Forbid();
        if (user is not null && await db.Memberships.AnyAsync(m => m.UserId == user.Id, ct))
            return await ResolveRegistration(input.OrganizationId, ct);

        if (user is null)
        {
            user = new UserAccount
            {
                Id = Guid.NewGuid(),
                NeonAuthSubject = Subject,
                Email = email,
                Role = "student",
                DisplayName = input.DisplayName.Trim()
            };
            db.Add(user);
        }
        db.Memberships.Add(new OrganizationMembership { UserId = user.Id, OrganizationId = input.OrganizationId });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return await ResolveRegistration(input.OrganizationId, ct);
        }
        return await Current(ct);
    }

    private async Task<IActionResult> ResolveRegistration(Guid organization, CancellationToken ct)
    {
        var matches = await db.Memberships.AnyAsync(m => m.User.NeonAuthSubject == Subject
            && m.User.DisabledAt == null && m.User.Role == "student" && m.OrganizationId == organization, ct);
        if (matches) return await Current(ct);
        return Conflict();
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RegisterStudentRequest(Guid OrganizationId, [Required, StringLength(FieldLengths.DisplayName)] string DisplayName);
