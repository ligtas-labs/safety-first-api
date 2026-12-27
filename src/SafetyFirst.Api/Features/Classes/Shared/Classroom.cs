using SafetyFirst.Api.Features.Courses;

namespace SafetyFirst.Api.Features.Classes;

public sealed class Classroom
{
    public Guid Id { get; set; }
    public Guid? OrganizationId { get; set; }
    public Guid? CourseId { get; set; }
    public Course? Course { get; set; }
    public string? StubCode { get; set; }
    public Guid TeacherId { get; set; }
    public string? LegacyName { get; set; }
    public required string Term { get; set; }
    public DateOnly? StartsOn { get; set; }
    public DateOnly? EndsOn { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public string? JoinCode { get; set; }
    public string? JoinCodeHash { get; set; }
    public DateTimeOffset? CodeExpiresAt { get; set; }
}

internal static class ClassroomQueries
{
    internal const string StubCodeIndex = "IX_classes_course_id_stub_code";

    internal static DateOnly PhilippineToday() => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));

    internal static IQueryable<Classroom> Active(this IQueryable<Classroom> classrooms)
    {
        var today = PhilippineToday();
        return classrooms.Where(c => c.CourseId != null && c.ArchivedAt == null
            && (c.EndsOn == null || c.EndsOn >= today));
    }
}
