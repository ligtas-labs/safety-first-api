using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Organizations;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Identity;

[Authorize, ApiController, Route("api/account")]
public sealed class AccountController(SafetyFirstDbContext db, IConfiguration config) : ControllerBase
{
    private string? Subject => User.FindFirst("sub")?.Value;
    private bool Verified => !string.IsNullOrWhiteSpace(Subject)
        && bool.TryParse(User.FindFirst("emailVerified")?.Value, out var verified) && verified;
    private IQueryable<UserAccount> Caller => db.Set<UserAccount>().Where(x => x.NeonAuthSubject == Subject);

    [HttpGet]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<IActionResult> Current(CancellationToken ct)
    {
        if (!Verified) return Forbid();
        if (User.IsSuperadmin(config)) return Ok(new { status = "platformAdmin" });
        var user = await Caller.SingleOrDefaultAsync(ct);
        if (user is null) return Ok(new { status = "needsOnboarding" });
        if (user.DisabledAt.HasValue) return Forbid();
        var membership = await db.Memberships.Where(x => x.UserId == user.Id)
            .Select(x => new { id = x.OrganizationId, x.Organization.Name, x.IsManager, x.Organization.DisabledAt, x.SuspendedAt }).SingleOrDefaultAsync(ct);
        return Ok(new
        {
            status = membership is null ? "needsOrganization" : membership.DisabledAt != null ? "schoolDisabled" : membership.SuspendedAt != null ? user.Role == "student" ? "studentSuspended" : "teacherSuspended" : "active",
            user.Id,
            user.DisplayName,
            user.Email,
            user.Role,
            organization = membership
        });
    }

    [HttpGet("organizations")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<IActionResult> Organizations(CancellationToken ct)
    {
        if (!Verified || await Caller.AnyAsync(u => u.DisabledAt != null, ct)) return Forbid();
        return Ok(await db.Organizations.Where(x => x.DisabledAt == null).OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.Name, x.Description }).ToListAsync(ct));
    }

    [HttpPost("student")]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(409)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Register(StudentRegistration input, CancellationToken ct)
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

    [HttpPatch]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Update(ProfileUpdate input, CancellationToken ct)
    {
        if (!Verified) return Forbid();
        var updated = await Caller.Where(u => u.DisabledAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.DisplayName, input.DisplayName.Trim()), ct);
        if (updated == 0) return Forbid();
        return await Current(ct);
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StudentRegistration(Guid OrganizationId, [Required, StringLength(FieldLengths.DisplayName)] string DisplayName);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProfileUpdate([Required, StringLength(FieldLengths.DisplayName)] string DisplayName);
