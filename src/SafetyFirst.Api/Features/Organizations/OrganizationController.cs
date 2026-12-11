using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Classes;
using SafetyFirst.Api.Features.Identity;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Organizations;

[ApiController, Authorize, Route("api/organization")]
public sealed class OrganizationController(SafetyFirstDbContext db, IConfiguration config) : ControllerBase
{
    private IQueryable<OrganizationMembership> Managers => db.CallerMembership(User)
        .Where(m => m.IsManager && m.User.Role == "organization_moderator");

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        if (!User.IsSuperadmin(config)) return Forbid();
        return Ok(await db.Organizations.OrderBy(o => o.Name).ThenBy(o => o.Id)
            .Select(o => new { o.Id, o.Name, o.Description, o.DisabledAt }).ToListAsync(ct));
    }

    [HttpGet("catalog")]
    public async Task<IActionResult> Catalog(CancellationToken ct,
        [FromQuery, Range(0, int.MaxValue)] int offset = 0, [FromQuery, Range(1, 50)] int limit = 10,
        [FromQuery, StringLength(FieldLengths.Search)] string? search = null,
        [FromQuery, RegularExpression("^(active|disabled)$")] string? status = null,
        [FromQuery, RegularExpression("^(name|created|status)$")] string sort = "name",
        [FromQuery, RegularExpression("^(asc|desc)$")] string direction = "asc")
    {
        if (!User.IsSuperadmin(config)) return Forbid();
        var schools = db.Organizations.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            schools = schools.Where(o => o.Name.ToLower().Contains(term));
        }
        if (status == "active") schools = schools.Where(o => o.DisabledAt == null);
        if (status == "disabled") schools = schools.Where(o => o.DisabledAt != null);
        var total = await schools.CountAsync(ct);
        var order = (sort, direction) switch
        {
            ("created", "asc") => schools.OrderBy(o => o.CreatedAt),
            ("created", _) => schools.OrderByDescending(o => o.CreatedAt),
            ("status", "asc") => schools.OrderBy(o => o.DisabledAt != null),
            ("status", _) => schools.OrderByDescending(o => o.DisabledAt != null),
            (_, "desc") => schools.OrderByDescending(o => o.Name),
            _ => schools.OrderBy(o => o.Name)
        };
        var items = await order.ThenBy(o => o.Id).Skip(offset).Take(limit)
            .Select(o => new
            {
                o.Id,
                o.Name,
                o.Description,
                o.DisabledAt,
                o.CreatedAt,
                activeTeachers = db.Memberships.Count(m => m.OrganizationId == o.Id && !m.IsManager
                    && m.User.Role == "teacher" && m.SuspendedAt == null && m.User.DisabledAt == null),
                activeStudents = db.Memberships.Count(m => m.OrganizationId == o.Id
                    && m.User.Role == "student" && m.SuspendedAt == null && m.User.DisabledAt == null),
                managers = db.Memberships.Where(m => m.OrganizationId == o.Id && m.IsManager
                        && m.User.Role == "organization_moderator")
                    .OrderBy(m => m.User.DisplayName).ThenBy(m => m.UserId)
                    .Select(m => new { id = m.UserId, name = m.User.DisplayName }).ToList()
            }).ToListAsync(ct);
        return Ok(new { items, total, offset, limit });
    }

    [HttpPatch("{id:guid}/status")]
    public async Task<IActionResult> SetStatus(Guid id, OrganizationStatus input, CancellationToken ct)
    {
        if (!User.IsSuperadmin(config)) return Forbid();
        var now = DateTimeOffset.UtcNow;
        var changed = await db.Organizations.Where(o => o.Id == id).ExecuteUpdateAsync(
            update => update.SetProperty(o => o.DisabledAt, o => input.Disabled ? o.DisabledAt ?? now : null), ct);
        return changed == 0 ? NotFound() : NoContent();
    }

    [HttpPost]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(409)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Create(OrganizationDetails input, CancellationToken ct)
    {
        if (!User.IsSuperadmin(config)) return Forbid();
        var org = new Organization { Name = input.Name.Trim(), Description = input.Description.Trim(), JoinCodePrefix = string.IsNullOrWhiteSpace(input.JoinCodePrefix) ? null : input.JoinCodePrefix.ToUpperInvariant() };
        db.Organizations.Add(org);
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

    [HttpGet("details")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<IActionResult> Details(CancellationToken ct)
    {
        var organization = await Managers.Select(m => new
        {
            Id = m.OrganizationId,
            m.Organization.Name,
            m.Organization.Description
        }).SingleOrDefaultAsync(ct);
        return organization is null ? Forbid() : Ok(organization);
    }

    [HttpGet("directory")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<IActionResult> Directory(CancellationToken ct)
    {
        var manager = await Managers.Select(m => new
        {
            m.OrganizationId,
            m.Organization.Name,
            m.Organization.Description
        }).SingleOrDefaultAsync(ct);
        if (manager is null) return Forbid();
        var people = await db.Memberships.Where(m => m.OrganizationId == manager.OrganizationId)
            .OrderBy(m => m.User.DisplayName).Select(m => new { m.User.Id, m.User.DisplayName, m.User.Role, m.IsManager, m.SuspendedAt }).ToListAsync(ct);
        var classes = await (from classroom in db.Set<Classroom>()
                             join teacher in db.Set<UserAccount>() on classroom.TeacherId equals teacher.Id
                             where classroom.OrganizationId == manager.OrganizationId
                             orderby classroom.Course == null ? classroom.LegacyName ?? "Archived class" : classroom.Course.Title
                             select new
                             {
                                 classroom.Id,
                                 Name = classroom.Course == null ? classroom.LegacyName ?? "Archived class" : classroom.Course.Title,
                                 classroom.TeacherId,
                                 teacherName = teacher.DisplayName,
                                 roster = (from enrollment in db.Set<Enrollment>()
                                           join member in db.Memberships on enrollment.StudentId equals member.UserId
                                           where enrollment.ClassId == classroom.Id && enrollment.Status == "approved"
                                               && member.OrganizationId == classroom.OrganizationId
                                           select new { member.User.Id, member.User.DisplayName }).ToList()
                             }).ToListAsync(ct);
        return Ok(new { organization = manager, people, classes });
    }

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
        return Ok(new
        {
            activity.pendingRequests,
            activity.pendingInvitations,
            activity.activeTeachers,
            activity.activeStudents,
            pendingInvitationEmails = await pendingEmails.OrderBy(email => email).Take(10).ToArrayAsync(ct)
        });
    }
}

public sealed record OrganizationDetails([Required, StringLength(FieldLengths.OrganizationName)] string Name, [StringLength(FieldLengths.OrganizationDescription)] string Description,
    [RegularExpression("^[A-Za-z]{2,3}$")] string? JoinCodePrefix = null);

public sealed record OrganizationStatus(bool Disabled);
