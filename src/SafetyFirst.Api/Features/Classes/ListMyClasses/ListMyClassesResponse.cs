using System.Text.Json.Serialization;

namespace SafetyFirst.Api.Features.Classes;

public sealed record ListMyClassesResponse(Guid Id, string Name, Guid? CourseId, string? CourseCode, string? StubCode,
    string Term, DateOnly? StartsOn, DateOnly? EndsOn, bool Archived, string TeacherName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? JoinCode,
    DateTimeOffset? CodeExpiresAt, List<EnrollmentPerson>? Requests, List<EnrollmentPerson>? Roster);
