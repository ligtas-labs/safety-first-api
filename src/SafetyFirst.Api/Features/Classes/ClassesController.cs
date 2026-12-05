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
    public async Task<IActionResult> Mine([FromQuery] bool archived, CancellationToken ct)
    {
        var member = await db.CallerMembership(User).Include(m => m.User).SingleOrDefaultAsync(ct);
        if (member is null) return Forbid();
        var classes = (archived ? ArchivedClasses() : ActiveClasses()).Where(c => c.OrganizationId == member.OrganizationId);
        if (member.User.Role == "teacher")
            return Ok(await classes.Where(c => c.TeacherId == member.UserId).Select(c => new { c.Id, Name = c.Course == null ? c.Name : c.Course.Title, c.CourseId, courseCode = c.Course == null ? null : c.Course.Code, c.StubCode, c.Term, c.StartsOn, c.EndsOn, archived, joinCode = archived ? null : c.JoinCode, teacherName = member.User.DisplayName,
                requests = (from e in db.Set<Enrollment>() join m in db.Memberships on e.StudentId equals m.UserId
                    where e.ClassId == c.Id && m.OrganizationId == c.OrganizationId && !archived && e.Status == "pending"
                    select new { e.Id, m.User.DisplayName }).ToList() }).ToListAsync(ct));
        return Ok(await (from c in classes join e in db.Set<Enrollment>() on c.Id equals e.ClassId
            join teacher in db.Set<UserAccount>() on c.TeacherId equals teacher.Id
            where e.StudentId == member.UserId && (!archived || e.Status == "approved")
            select new { c.Id, Name = c.Course == null ? c.Name : c.Course.Title, c.CourseId, courseCode = c.Course == null ? null : c.Course.Code, c.StubCode, c.Term, c.StartsOn, c.EndsOn, archived, teacherName = teacher.DisplayName, e.Status }).ToListAsync(ct));
    }

    [HttpPost]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Create(CreateClass input, CancellationToken ct)
    {
        var teacher = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher", ct);
        if (teacher is null) return Forbid();
        if (input.CourseId is not { } courseId) return BadRequest("Select a course before creating a class.");
        if (input.StartsOn is not { } start || input.EndsOn is not { } end || end < start)
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                [nameof(input.StartsOn)] = ["Enter a valid class date range."],
                [nameof(input.EndsOn)] = ["End date must be on or after the start date."]
            }));
        var course = await db.Set<Course>().SingleOrDefaultAsync(
            c => c.Id == courseId && c.OrganizationId == teacher.OrganizationId, ct);
        if (course is null) return BadRequest("Select a course from your organization.");
        var code = await NewJoinCode(teacher.OrganizationId, input.StartsOn, ct);
        var classroom = new Classroom { TeacherId = teacher.UserId, OrganizationId = teacher.OrganizationId,
            Name = course.Title, CourseId = course.Id, StubCode = NormalizeStub(input.StubCode), Term = FormatTerm(start, end), StartsOn = input.StartsOn, EndsOn = input.EndsOn, JoinCodeHash = Digest(code), JoinCode = code };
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
    public async Task<IActionResult> Update(Guid classId, UpdateClass input, CancellationToken ct)
    {
        var classes = await OwnedActiveClass(classId, ct);
        if (classes is null) return Forbid();

        var stubCode = NormalizeStub(input.StubCode);
        var term = input.StartsOn is { } start && input.EndsOn is { } end ? FormatTerm(start, end) : null;
        var changed = await classes.ExecuteUpdateAsync(set => set
            .SetProperty(c => c.StubCode, c => input.StubCode == null ? c.StubCode : stubCode)
            .SetProperty(c => c.Term, c => term ?? c.Term)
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

    [HttpPost("{classId:guid}/republish")]
    [ProducesResponseType(204)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Republish(Guid classId, RepublishClass input, CancellationToken ct)
    {
        var teacher = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher", ct);
        if (teacher is null) return Forbid();

        var archived = ArchivedClasses().Where(c => c.CourseId != null && c.Id == classId && c.TeacherId == teacher.UserId
            && c.OrganizationId == teacher.OrganizationId);
        var schedule = await archived.Select(c => new { c.StartsOn, c.EndsOn, c.Term }).SingleOrDefaultAsync(ct);
        if (schedule is null) return NotFound();
        var end = input.EndsOn ?? schedule.EndsOn;
        if (end is { } date && (date < Today() || (schedule.StartsOn is { } startDate && date < startDate)))
            return BadRequest("Set an end date on or after today and the class start date.");

        var term = schedule.StartsOn is { } start && end is { } finish
            ? FormatTerm(start, finish)
            : schedule.Term;
        var changed = await archived.ExecuteUpdateAsync(set => set
            .SetProperty(c => c.ArchivedAt, (DateTimeOffset?)null)
            .SetProperty(c => c.EndsOn, end)
            .SetProperty(c => c.Term, term), ct);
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
    public async Task<IActionResult> InitializeCode(Guid classId, [FromQuery] bool replace, CancellationToken ct)
    {
        var teacher = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher", ct);
        if (teacher is null) return Forbid();

        var ownClass = ActiveClasses().Where(c => c.Id == classId && c.TeacherId == teacher.UserId
            && c.OrganizationId == teacher.OrganizationId);
        var target = await ownClass.Select(c => new { c.StartsOn }).SingleOrDefaultAsync(ct);
        if (target is null) return NotFound();
        var code = await NewJoinCode(teacher.OrganizationId, target.StartsOn, ct);
        var hash = Digest(code);
        await ownClass.Where(c => replace || c.JoinCode == null)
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
        var today = Today();
        return db.Set<Classroom>().Where(c => c.CourseId != null && c.ArchivedAt == null && (c.EndsOn == null || c.EndsOn >= today));
    }

    private IQueryable<Classroom> ArchivedClasses()
    {
        var today = Today();
        return db.Set<Classroom>().Where(c => c.CourseId == null || c.ArchivedAt != null || c.EndsOn < today);
    }

    private static string FormatTerm(DateOnly start, DateOnly end) =>
        FormattableString.Invariant($"{start:yyyy-MM-dd} to {end:yyyy-MM-dd}");

    private static DateOnly Today() => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));

    private async Task<string> NewJoinCode(Guid organizationId, DateOnly? startsOn, CancellationToken ct)
    {
        var organizations = db.Organizations.Where(o => o.Id == organizationId);
        var organization = await organizations.Select(o => new { o.Name, o.JoinCodePrefix }).SingleAsync(ct);
        var prefix = organization.JoinCodePrefix;
        if (prefix is null)
        {
            var words = System.Text.RegularExpressions.Regex.Matches(organization.Name.ToUpperInvariant(), "[A-Z]+");
            var suggestion = words.Count > 1
                ? string.Concat(words.Take(3).Select(word => word.Value[0]))
                : words.FirstOrDefault()?.Value ?? "ORG";
            suggestion = suggestion.Length < 2 ? "ORG" : suggestion[..Math.Min(suggestion.Length, 3)];
            await organizations.Where(o => o.JoinCodePrefix == null)
                .ExecuteUpdateAsync(set => set.SetProperty(o => o.JoinCodePrefix, suggestion), ct);
            prefix = await organizations.Select(o => o.JoinCodePrefix).SingleAsync(ct);
        }

        var year = startsOn?.Year ?? DateTime.UtcNow.AddHours(8).Year;
        var suffix = RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 8);
        return FormattableString.Invariant($"{prefix}-{year:D4}-{suffix}");
    }

    private static string? NormalizeStub(string? code) => string.IsNullOrWhiteSpace(code) ? null : code.Trim();

    private static string Digest(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
}

public sealed record CreateClass(
    Guid? CourseId,
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    [StringLength(40)] string? StubCode);

public sealed record UpdateClass(
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    [StringLength(40)] string? StubCode) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartsOn is null && EndsOn is null) yield break;
        if (StartsOn is null || EndsOn is null || EndsOn < StartsOn)
            yield return new ValidationResult("Enter both dates, with the end date on or after the start date.", [nameof(StartsOn), nameof(EndsOn)]);
    }
}

public sealed record ClassCode([Required, StringLength(64)] string Code);

public sealed record RepublishClass(DateOnly? EndsOn);
