using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Classes;
using SafetyFirst.Api.Features.Identity;

namespace SafetyFirst.Api.Features.Organizations;

[ApiController, Authorize, Route("api/organization")]
public sealed class OrganizationController(SafetyFirstDbContext db) : ControllerBase
{
    private IQueryable<OrganizationMembership> Managers => db.CallerMembership(User)
        .Where(m => m.IsManager && m.User.Role == "teacher");

    [HttpPost]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(409)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Create(OrganizationDetails input, CancellationToken ct)
    {
        var teacher = await db.ActiveCaller(User).SingleOrDefaultAsync(u => u.Role == "teacher", ct);
        if (teacher is null) return Forbid();
        if (await db.Memberships.AnyAsync(m => m.UserId == teacher.Id, ct)) return Conflict();
        var org = new Organization { Name = input.Name.Trim(), Description = input.Description.Trim(), JoinCodePrefix = string.IsNullOrWhiteSpace(input.JoinCodePrefix) ? null : input.JoinCodePrefix.ToUpperInvariant() };
        db.Memberships.Add(new OrganizationMembership { UserId = teacher.Id, Organization = org, IsManager = true });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Conflict(); }
        return Ok(new { org.Id, org.Name, org.Description });
    }

    [HttpPatch]
    [ProducesResponseType(204)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Edit(OrganizationDetails input, CancellationToken ct)
    {
        var ids = Managers.Select(m => m.OrganizationId);
        var changed = await db.Organizations.Where(o => ids.Contains(o.Id)).ExecuteUpdateAsync(s =>
            s.SetProperty(o => o.Name, input.Name.Trim()).SetProperty(o => o.Description, input.Description.Trim()), ct);
        return changed == 1 ? NoContent() : Forbid();
    }

    [HttpGet("directory")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<IActionResult> Directory(CancellationToken ct)
    {
        var manager = await Managers.Select(m => new { m.OrganizationId, m.Organization.Name,
            m.Organization.Description }).SingleOrDefaultAsync(ct);
        if (manager is null) return Forbid();
        var people = await db.Memberships.Where(m => m.OrganizationId == manager.OrganizationId)
            .OrderBy(m => m.User.DisplayName).Select(m => new { m.User.Id, m.User.DisplayName, m.User.Role }).ToListAsync(ct);
        var classes = await (from classroom in db.Set<Classroom>()
            join teacher in db.Set<UserAccount>() on classroom.TeacherId equals teacher.Id
            where classroom.OrganizationId == manager.OrganizationId
            orderby classroom.Course == null ? classroom.LegacyName ?? "Archived class" : classroom.Course.Title
            select new { classroom.Id, Name = classroom.Course == null ? classroom.LegacyName ?? "Archived class" : classroom.Course.Title, classroom.TeacherId, teacherName = teacher.DisplayName,
                roster = (from enrollment in db.Set<Enrollment>()
                    join member in db.Memberships on enrollment.StudentId equals member.UserId
                    where enrollment.ClassId == classroom.Id && enrollment.Status == "approved"
                        && member.OrganizationId == classroom.OrganizationId
                    select new { member.User.Id, member.User.DisplayName }).ToList() }).ToListAsync(ct);
        return Ok(new { organization = manager, people, classes });
    }
}

public sealed record OrganizationDetails([Required, StringLength(160)] string Name, [StringLength(2000)] string Description,
    [RegularExpression("^[A-Za-z]{2,3}$")] string? JoinCodePrefix = null);
