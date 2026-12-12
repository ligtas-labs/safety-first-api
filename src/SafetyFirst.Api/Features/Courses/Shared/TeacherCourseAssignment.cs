using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Courses;

[Table("teacher_course_assignments")]
[PrimaryKey(nameof(TeacherId), nameof(CourseId))]
public sealed class TeacherCourseAssignment
{
    [Column("teacher_id"), ForeignKey(nameof(Membership))]
    public Guid TeacherId { get; set; }

    [Column("course_id"), ForeignKey(nameof(Course))]
    public Guid CourseId { get; set; }

    public OrganizationMembership Membership { get; set; } = null!;
    public Course Course { get; set; } = null!;

    // Inside a transaction, serialize course assignment changes with creating or reopening classes.
    internal static Task<OrganizationMembership?> LockTeacherAsync(
        SafetyFirstDbContext db, Guid userId, Guid organizationId, CancellationToken ct) =>
        db.Memberships.FromSql($"""
            SELECT * FROM organization_memberships
            WHERE user_id = {userId} AND organization_id = {organizationId} AND NOT is_manager
            FOR NO KEY UPDATE
            """).SingleOrDefaultAsync(ct);

    internal static Task<bool> AllowsClassAsync(
        SafetyFirstDbContext db, OrganizationMembership teacher, Guid courseId, CancellationToken ct) =>
        db.TeacherCourseAssignments.AnyAsync(assignment =>
            assignment.TeacherId == teacher.UserId && assignment.CourseId == courseId
            && assignment.Membership.SuspendedAt == null
            && assignment.Membership.User.DisabledAt == null
            && assignment.Membership.Organization.DisabledAt == null, ct);
}
