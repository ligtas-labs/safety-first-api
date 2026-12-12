using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Courses;
using SafetyFirst.Api.Features.Identity;
using SafetyFirst.Api.Features.Organizations;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Classes;

[Authorize, ApiController, Route("api/classes")]
public sealed class ClassesController(SafetyFirstDbContext db) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ClassEnrollmentView[]>(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [EndpointSummary("List the caller's classes and enrollment statuses")]
    [EndpointDescription("Teachers receive their own roster and pending requests. Students receive only their own status. Set enrolledOnly=true to list approved student memberships only.")]
    public async Task<IActionResult> Mine([FromQuery] bool archived, [FromQuery] bool enrolledOnly, CancellationToken ct)
    {
        var member = await db.CallerMembership(User).Include(m => m.User).SingleOrDefaultAsync(ct);
        if (member is null) return Forbid();
        var classes = (archived ? ArchivedClasses() : ActiveClasses()).Where(c => c.OrganizationId == member.OrganizationId);
        if (member.User.Role == "teacher")
            return Ok(await classes.Where(c => c.TeacherId == member.UserId).Select(c => new ClassEnrollmentView(c.Id, c.Course == null ? c.LegacyName ?? "Archived class" : c.Course.Title, c.CourseId, c.Course == null ? null : c.Course.Code, c.StubCode, c.Term, c.StartsOn, c.EndsOn, archived, member.User.DisplayName, null, archived ? null : c.JoinCode, archived ? null : c.CodeExpiresAt, (from e in db.Set<Enrollment>()
                                                                                                                                                                                                                                                                                                                                                                                                       join m in db.Memberships on e.StudentId equals m.UserId
                                                                                                                                                                                                                                                                                                                                                                                                       where e.ClassId == c.Id && m.OrganizationId == c.OrganizationId && !archived && e.Status == "pending"
                                                                                                                                                                                                                                                                                                                                                                                                       orderby m.User.DisplayName, e.Id
                                                                                                                                                                                                                                                                                                                                                                                                       select new EnrollmentPerson(e.Id, m.User.DisplayName)).ToList(),
                (from e in db.Set<Enrollment>()
                 join m in db.Memberships on e.StudentId equals m.UserId
                 where e.ClassId == c.Id && m.OrganizationId == c.OrganizationId && e.Status == "approved"
                 orderby m.User.DisplayName, e.Id
                 select new EnrollmentPerson(e.Id, m.User.DisplayName)).ToList())).ToListAsync(ct));
        if (member.User.Role != "student") return Forbid();
        return Ok(await (from c in classes
                         join e in db.Set<Enrollment>() on c.Id equals e.ClassId
                         join teacher in db.Set<UserAccount>() on c.TeacherId equals teacher.Id
                         where e.StudentId == member.UserId && (!(archived || enrolledOnly) || e.Status == "approved")
                         select new ClassEnrollmentView(c.Id, c.Course == null ? c.LegacyName ?? "Archived class" : c.Course.Title, c.CourseId, c.Course == null ? null : c.Course.Code, c.StubCode, c.Term, c.StartsOn, c.EndsOn, archived, teacher.DisplayName, e.Status, null, null, null, null)).ToListAsync(ct));
    }

    [HttpPost]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(415)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<IActionResult> Create(CreateClass input, CancellationToken ct)
    {
        var teacher = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher" && !m.IsManager, ct);
        if (teacher is null) return Forbid();
        if (input.CourseId is not { } courseId) return BadRequest("Select a course before creating a class.");
        if (input.StartsOn is not { } start || input.EndsOn is not { } end || end < start)
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                [nameof(input.StartsOn)] = ["Enter a valid class date range."],
                [nameof(input.EndsOn)] = ["End date must be on or after the start date."]
            }));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await TeacherCourseAssignment.LockTeacherAsync(db, teacher.UserId, teacher.OrganizationId, ct) is null)
            return Forbid();
        var course = await Course.LockAsync(db, courseId, teacher.OrganizationId, ct);
        if (course is null || course.UnpublishedAt is not null) return BadRequest("Select a published course from your organization.");
        if (!await TeacherCourseAssignment.AllowsClassAsync(db, teacher, courseId, ct))
            return Forbid();
        var code = await NewJoinCode(teacher.OrganizationId, input.StartsOn, ct);
        var classroom = new Classroom
        {
            TeacherId = teacher.UserId,
            OrganizationId = teacher.OrganizationId,
            CourseId = course.Id,
            StubCode = NormalizeStub(input.StubCode),
            Term = FormatTerm(start, end),
            StartsOn = input.StartsOn,
            EndsOn = input.EndsOn,
            JoinCodeHash = Digest(code),
            JoinCode = code
        };
        db.Add(classroom);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException postgres && IsDuplicateStub(postgres))
        {
            return DuplicateStub();
        }
        await transaction.CommitAsync(ct);
        return Ok(new { classroom.Id, joinCode = code, classroom.CodeExpiresAt });
    }

    [HttpPatch("{classId:guid}")]
    [ProducesResponseType(204)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<IActionResult> Update(Guid classId, UpdateClass input, CancellationToken ct)
    {
        var classes = await OwnedActiveClass(classId, ct);
        if (classes is null) return Forbid();

        var stubCode = NormalizeStub(input.StubCode);
        var term = input.StartsOn is { } start && input.EndsOn is { } end ? FormatTerm(start, end) : null;
        try
        {
            var changed = await classes.ExecuteUpdateAsync(set => set
                .SetProperty(c => c.StubCode, c => input.StubCode == null ? c.StubCode : stubCode)
                .SetProperty(c => c.Term, c => term ?? c.Term)
                .SetProperty(c => c.StartsOn, c => input.StartsOn ?? c.StartsOn)
                .SetProperty(c => c.EndsOn, c => input.EndsOn ?? c.EndsOn), ct);
            return changed == 1 ? NoContent() : NotFound();
        }
        catch (PostgresException ex) when (IsDuplicateStub(ex))
        {
            return DuplicateStub();
        }
    }

    [HttpPost("{classId:guid}/archive")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Archive(Guid classId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var classes = await OwnedActiveClass(classId, ct);
        if (classes is null) return Forbid();

        var owner = await classes.Select(c => new { c.OrganizationId, c.TeacherId, c.CourseId }).SingleOrDefaultAsync(ct);
        if (owner?.OrganizationId is not { } organizationId) return NotFound();

        // Match the lock order used by class creation and republishing.
        var membership = await TeacherCourseAssignment.LockTeacherAsync(db, owner.TeacherId, organizationId, ct);
        if (membership is null || membership.SuspendedAt is not null) return Forbid();
        if (owner.CourseId is { } courseId && await Course.LockAsync(db, courseId, organizationId, ct) is null)
            return NotFound();

        var archivedAt = DateTimeOffset.UtcNow;
        var changed = await classes.Where(c => c.CourseId == owner.CourseId).ExecuteUpdateAsync(set => set
            .SetProperty(c => c.ArchivedAt, archivedAt), ct);
        if (changed != 1) return NotFound();

        await transaction.CommitAsync(ct);
        return NoContent();
    }

    [HttpPost("{classId:guid}/republish")]
    [ProducesResponseType(204)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<IActionResult> Republish(Guid classId, RepublishClass input, CancellationToken ct)
    {
        var teacher = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher" && !m.IsManager, ct);
        if (teacher is null) return Forbid();

        var archived = ArchivedClasses().Where(c => c.CourseId != null && c.Id == classId && c.TeacherId == teacher.UserId
            && c.OrganizationId == teacher.OrganizationId);
        var schedule = await archived.Select(c => new { c.CourseId, c.StartsOn, c.EndsOn, c.Term }).SingleOrDefaultAsync(ct);
        if (schedule?.CourseId is not { } courseId) return NotFound();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await TeacherCourseAssignment.LockTeacherAsync(db, teacher.UserId, teacher.OrganizationId, ct) is null)
            return Forbid();
        var course = await Course.LockAsync(db, courseId, teacher.OrganizationId, ct);
        if (course is null) return NotFound();
        if (course.UnpublishedAt is not null)
            return Problem(statusCode: 409, detail: "Publish the course before republishing this class.");
        if (!await TeacherCourseAssignment.AllowsClassAsync(db, teacher, courseId, ct))
            return Forbid();
        var end = input.EndsOn ?? schedule.EndsOn;
        if (end is { } date && (date < ClassroomQueries.PhilippineToday() || (schedule.StartsOn is { } startDate && date < startDate)))
            return BadRequest("Set an end date on or after today and the class start date.");

        var term = schedule.StartsOn is { } start && end is { } finish
            ? FormatTerm(start, finish)
            : schedule.Term;
        var changed = await archived.Where(c => c.CourseId == courseId).ExecuteUpdateAsync(set => set
            .SetProperty(c => c.ArchivedAt, (DateTimeOffset?)null)
            .SetProperty(c => c.EndsOn, end)
            .SetProperty(c => c.Term, term), ct);
        await transaction.CommitAsync(ct);
        return changed == 1 ? NoContent() : NotFound();
    }

    private async Task<IQueryable<Classroom>?> OwnedActiveClass(Guid classId, CancellationToken ct)
    {
        var teacher = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher" && !m.IsManager, ct);
        if (teacher is null) return null;

        return ActiveClasses().Where(c => c.Id == classId && c.TeacherId == teacher.UserId
            && c.OrganizationId == teacher.OrganizationId);
    }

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

    [HttpPost("join")]
    [EnableRateLimiting(ApiRateLimiting.ClassJoinPolicy)]
    [ProducesResponseType<ProblemDetails>(429)]
    [EndpointSummary("Request enrollment with a class code")]
    [EndpointDescription("A valid code creates one pending request per student and class. A valid code reopens denied or revoked requests as pending. Pending or approved requests retain their status.")]
    [ProducesResponseType<EnrollmentStatus>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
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
        if (reopened == 1) return Ok(new EnrollmentStatus("pending"));

        var existing = await records.Select(e => e.Status).SingleOrDefaultAsync(ct);
        if (existing is not null) return Ok(new EnrollmentStatus(existing));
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
            return Ok(new EnrollmentStatus(await records.Select(e => e.Status).SingleAsync(ct)));
        }
        return Ok(new EnrollmentStatus("pending"));
    }

    [HttpPost("{classId:guid}/enrollments/{enrollmentId:guid}/approve")]
    [EndpointSummary("Approve a pending enrollment")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public Task<IActionResult> Approve(Guid classId, Guid enrollmentId, CancellationToken ct) =>
        DecideEnrollment(classId, [enrollmentId], "pending", "approved", ct);

    [HttpPost("{classId:guid}/enrollments/{enrollmentId:guid}/deny")]
    [EndpointSummary("Deny a pending enrollment")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public Task<IActionResult> Deny(Guid classId, Guid enrollmentId, CancellationToken ct) =>
        DecideEnrollment(classId, [enrollmentId], "pending", "denied", ct);

    [HttpPost("{classId:guid}/enrollments/{enrollmentId:guid}/revoke")]
    [EndpointSummary("Revoke an approved enrollment")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public Task<IActionResult> Revoke(Guid classId, Guid enrollmentId, CancellationToken ct) =>
        DecideEnrollment(classId, [enrollmentId], "approved", "revoked", ct);

    [HttpPost("{classId:guid}/enrollments/batch")]
    public async Task<IActionResult> DecideEnrollments(Guid classId, EnrollmentDecisionBatch input, CancellationToken ct)
    {
        var ids = input.EnrollmentIds.Distinct().ToArray();
        if (ids.Length != input.EnrollmentIds.Length || ids.Contains(Guid.Empty))
            return BadRequest("Select distinct enrollments.");

        var (required, next) = input.Action switch
        {
            "approve" => ("pending", "approved"),
            "deny" => ("pending", "denied"),
            _ => ("approved", "revoked")
        };
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var result = await DecideEnrollment(classId, ids, required, next, ct);
        if (result is NoContentResult) await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<IActionResult> DecideEnrollment(Guid classId, Guid[] enrollmentIds, string requiredStatus,
        string nextStatus, CancellationToken ct)
    {
        var teacher = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher" && !m.IsManager, ct);
        if (teacher is null) return Forbid();
        var ownClass = ActiveClasses().Where(c => c.Id == classId && c.TeacherId == teacher.UserId
            && c.OrganizationId == teacher.OrganizationId);
        var studentIds = db.Memberships.Where(m => m.OrganizationId == teacher.OrganizationId && m.User.Role == "student")
            .Select(m => m.UserId);
        var enrollment = db.Set<Enrollment>().Where(e => enrollmentIds.Contains(e.Id)
            && ownClass.Any(c => c.Id == e.ClassId) && studentIds.Contains(e.StudentId));
        var eligible = enrollment.Where(e => e.Status == requiredStatus);
        var changed = nextStatus == "approved"
            ? await eligible.ExecuteUpdateAsync(set => set.SetProperty(e => e.Status, nextStatus)
                .SetProperty(e => e.ApprovedById, teacher.UserId).SetProperty(e => e.JoinedAt, DateTimeOffset.UtcNow), ct)
            : await eligible.ExecuteUpdateAsync(set => set.SetProperty(e => e.Status, nextStatus), ct);
        if (changed == enrollmentIds.Length) return NoContent();
        if (enrollmentIds.Length > 1)
            return Problem(statusCode: 409, detail: "Some selected enrollments are no longer eligible. No enrollments were changed.");
        return await enrollment.AnyAsync(ct)
            ? Problem(statusCode: 409, detail: "The enrollment status has changed. Refresh before trying again.")
            : NotFound();
    }

    private IQueryable<Classroom> ActiveClasses() => db.Set<Classroom>().Active();

    private IQueryable<Classroom> ArchivedClasses()
    {
        var today = ClassroomQueries.PhilippineToday();
        return db.Set<Classroom>().Where(c => c.CourseId == null || c.ArchivedAt != null || c.EndsOn < today);
    }

    private static string FormatTerm(DateOnly start, DateOnly end) =>
        FormattableString.Invariant($"{start:yyyy-MM-dd} to {end:yyyy-MM-dd}");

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

    private IActionResult DuplicateStub() =>
        Problem(statusCode: 409, detail: "This course already has a class with that stub code.");

    private static bool IsDuplicateStub(PostgresException error) =>
        error.SqlState == PostgresErrorCodes.UniqueViolation && error.ConstraintName == ClassroomQueries.StubCodeIndex;

    private static string? NormalizeStub(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();

    private static string Digest(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
}

public sealed record CreateClass(
    Guid? CourseId,
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    [StringLength(FieldLengths.ClassStub)] string? StubCode);

public sealed record UpdateClass(
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    [StringLength(FieldLengths.ClassStub)] string? StubCode) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartsOn is null && EndsOn is null) yield break;
        if (StartsOn is null || EndsOn is null || EndsOn < StartsOn)
            yield return new ValidationResult("Enter both dates, with the end date on or after the start date.", [nameof(StartsOn), nameof(EndsOn)]);
    }
}

public sealed record ClassCode([Required, StringLength(FieldLengths.ClassCode)] string Code);

public sealed record RepublishClass(DateOnly? EndsOn);


public sealed record ClassJoinCode(Guid Id, string? JoinCode, DateTimeOffset? CodeExpiresAt);
public sealed record EnrollmentStatus(string Status);
public sealed record EnrollmentPerson(Guid Id, string DisplayName);
public sealed record ClassEnrollmentView(Guid Id, string Name, Guid? CourseId, string? CourseCode, string? StubCode,
    string Term, DateOnly? StartsOn, DateOnly? EndsOn, bool Archived, string TeacherName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? JoinCode,
    DateTimeOffset? CodeExpiresAt, List<EnrollmentPerson>? Requests, List<EnrollmentPerson>? Roster);

public sealed record EnrollmentDecisionBatch(
    [Required, MinLength(1), MaxLength(50)] Guid[] EnrollmentIds,
    [Required, RegularExpression("^(approve|deny|revoke)$")] string Action);
