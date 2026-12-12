using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Features.Courses;
using SafetyFirst.Api.Features.Organizations;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Classes;

public sealed partial class ClassesController
{
    [HttpPost]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(415)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<IActionResult> Create(CreateClassRequest input, CancellationToken ct)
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
        return Ok(new CreateClassResponse(classroom.Id, code, classroom.CodeExpiresAt));
    }
}

public sealed record CreateClassRequest(
    Guid? CourseId,
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    [StringLength(FieldLengths.ClassStub)] string? StubCode);

public sealed record CreateClassResponse(Guid Id, string JoinCode, DateTimeOffset? CodeExpiresAt);
