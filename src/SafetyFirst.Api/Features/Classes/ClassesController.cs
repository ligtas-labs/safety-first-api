using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Identity;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Classes;

[Authorize, ApiController, Route("api/classes")]
public sealed class ClassesController(SafetyFirstDbContext db) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<IActionResult> Mine(CancellationToken ct)
    {
        var member = await db.CallerMembership(User).Include(m => m.User).SingleOrDefaultAsync(ct);
        if (member is null) return Forbid();
        var classes = ActiveClasses().Where(c => c.OrganizationId == member.OrganizationId);
        if (member.User.Role == "teacher")
            return Ok(await classes.Where(c => c.TeacherId == member.UserId).Select(c => new { c.Id, c.Name, c.Term, c.StartsOn, c.EndsOn, c.JoinCode, teacherName = member.User.DisplayName,
                requests = (from e in db.Set<Enrollment>() join m in db.Memberships on e.StudentId equals m.UserId
                    where e.ClassId == c.Id && m.OrganizationId == c.OrganizationId && e.Status == "pending"
                    select new { e.Id, m.User.DisplayName }).ToList() }).ToListAsync(ct));
        return Ok(await (from c in classes join e in db.Set<Enrollment>() on c.Id equals e.ClassId
            join teacher in db.Set<UserAccount>() on c.TeacherId equals teacher.Id
            where e.StudentId == member.UserId
            select new { c.Id, c.Name, c.Term, c.StartsOn, c.EndsOn, teacherName = teacher.DisplayName, e.Status }).ToListAsync(ct));
    }

    [HttpPost]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Create(ClassDetails input, CancellationToken ct)
    {
        var teacher = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher", ct);
        if (teacher is null) return Forbid();
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        var classroom = new Classroom { TeacherId = teacher.UserId, OrganizationId = teacher.OrganizationId,
            Name = input.Name.Trim(), Term = input.TermLabel, StartsOn = input.StartsOn, EndsOn = input.EndsOn, JoinCodeHash = Digest(code), JoinCode = code };
        db.Add(classroom);
        await db.SaveChangesAsync(ct);
        return Ok(new { classroom.Id, joinCode = code, classroom.CodeExpiresAt });
    }

    [HttpPatch("{classId:guid}")]
    [ProducesResponseType(204)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Update(Guid classId, ClassDetails input, CancellationToken ct)
    {
        var classes = await OwnedActiveClass(classId, ct);
        if (classes is null) return Forbid();

        var changed = await classes.ExecuteUpdateAsync(set => set
            .SetProperty(c => c.Name, input.Name.Trim())
            .SetProperty(c => c.Term, input.TermLabel)
            .SetProperty(c => c.StartsOn, c => input.StartsOn ?? c.StartsOn)
            .SetProperty(c => c.EndsOn, c => input.EndsOn ?? c.EndsOn), ct);
        return changed == 1 ? NoContent() : NotFound();
    }

    [HttpPost("{classId:guid}/archive")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Archive(Guid classId, CancellationToken ct)
    {
        var classes = await OwnedActiveClass(classId, ct);
        if (classes is null) return Forbid();

        var archivedAt = DateTimeOffset.UtcNow;
        var changed = await classes.ExecuteUpdateAsync(set => set
            .SetProperty(c => c.ArchivedAt, archivedAt), ct);
        return changed == 1 ? NoContent() : NotFound();
    }

    private async Task<IQueryable<Classroom>?> OwnedActiveClass(Guid classId, CancellationToken ct)
    {
        var teacher = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher", ct);
        if (teacher is null) return null;

        return ActiveClasses().Where(c => c.Id == classId && c.TeacherId == teacher.UserId
            && c.OrganizationId == teacher.OrganizationId);
    }

    [HttpPost("{classId:guid}/join-code")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> InitializeCode(Guid classId, CancellationToken ct)
    {
        var teacher = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher", ct);
        if (teacher is null) return Forbid();

        var ownClass = ActiveClasses().Where(c => c.Id == classId && c.TeacherId == teacher.UserId
            && c.OrganizationId == teacher.OrganizationId);
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        var hash = Digest(code);
        await ownClass.Where(c => c.JoinCode == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.JoinCodeHash, hash)
                .SetProperty(c => c.JoinCode, code).SetProperty(c => c.CodeExpiresAt, (DateTimeOffset?)null), ct);
        var result = await ownClass.Select(c => new { c.Id, c.JoinCode, c.CodeExpiresAt }).SingleOrDefaultAsync(ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("join")]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Join(ClassCode input, CancellationToken ct)
    {
        var student = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "student", ct);
        if (student is null) return Forbid();
        var digest = Digest(input.Code.Trim().ToUpperInvariant());
        var classId = await ActiveClasses().Where(c => c.OrganizationId == student.OrganizationId
            && (c.CodeExpiresAt == null || c.CodeExpiresAt > DateTimeOffset.UtcNow) && c.JoinCodeHash == digest)
            .Select(c => (Guid?)c.Id).SingleOrDefaultAsync(ct);
        if (classId is null) return BadRequest();
        var records = db.Set<Enrollment>().Where(e => e.StudentId == student.UserId && e.ClassId == classId);
        var existing = await records.Select(e => e.Status).SingleOrDefaultAsync(ct);
        if (existing is not null) return Ok(new { status = existing });
        db.Add(new Enrollment { ClassId = classId.Value, StudentId = student.UserId,
            RequestedAt = DateTimeOffset.UtcNow, Status = "pending" });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Ok(new { status = await records.Select(e => e.Status).SingleAsync(ct) });
        }
        return Ok(new { status = "pending" });
    }

    [HttpPost("{classId:guid}/enrollments/{enrollmentId:guid}/approve")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(409)]
    public async Task<IActionResult> Approve(Guid classId, Guid enrollmentId, CancellationToken ct)
    {
        var teacher = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher", ct);
        if (teacher is null) return Forbid();
        var ownsClass = await ActiveClasses().AnyAsync(c => c.Id == classId && c.TeacherId == teacher.UserId
            && c.OrganizationId == teacher.OrganizationId, ct);
        if (!ownsClass) return Forbid();
        var studentIds = db.Memberships.Where(m => m.OrganizationId == teacher.OrganizationId && m.User.Role == "student")
            .Select(m => m.UserId);
        var changed = await db.Set<Enrollment>().Where(e => e.Id == enrollmentId && e.ClassId == classId
            && studentIds.Contains(e.StudentId) && e.Status == "pending").ExecuteUpdateAsync(set => set
                .SetProperty(e => e.Status, "approved").SetProperty(e => e.ApprovedById, teacher.UserId)
                .SetProperty(e => e.JoinedAt, DateTimeOffset.UtcNow), ct);
        return changed == 1 ? NoContent() : Conflict();
    }

    private IQueryable<Classroom> ActiveClasses()
    {
        // A class remains active through its end date in Philippine time.
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));
        return db.Set<Classroom>().Where(c => c.ArchivedAt == null && (c.EndsOn == null || c.EndsOn >= today));
    }

    private static string Digest(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
}

public sealed record ClassDetails(
    [Required, StringLength(160)] string Name,
    [StringLength(80)] string? Term,
    DateOnly? StartsOn,
    DateOnly? EndsOn) : IValidatableObject
{
    public string TermLabel => StartsOn is { } start && EndsOn is { } end
        ? FormattableString.Invariant($"{start:yyyy-MM-dd} to {end:yyyy-MM-dd}")
        : Term?.Trim() ?? "";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartsOn is null && EndsOn is null)
        {
            if (string.IsNullOrWhiteSpace(Term))
                yield return new ValidationResult("Enter a class date range.", [nameof(StartsOn), nameof(EndsOn)]);
        }
        else if (StartsOn is null || EndsOn is null || EndsOn < StartsOn)
        {
            yield return new ValidationResult("End date must be on or after the start date.", [nameof(StartsOn), nameof(EndsOn)]);
        }
    }
}
public sealed record ClassCode([Required, StringLength(64)] string Code);
