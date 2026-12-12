using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Classes;

[Authorize, ApiController, Route("api/classes")]
public sealed partial class ClassesController(SafetyFirstDbContext db) : ControllerBase
{
    private async Task<IQueryable<Classroom>?> OwnedActiveClass(Guid classId, CancellationToken ct)
    {
        var teacher = await db.CallerMembership(User).SingleOrDefaultAsync(m => m.User.Role == "teacher" && !m.IsManager, ct);
        if (teacher is null) return null;

        return ActiveClasses().Where(c => c.Id == classId && c.TeacherId == teacher.UserId
            && c.OrganizationId == teacher.OrganizationId);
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
