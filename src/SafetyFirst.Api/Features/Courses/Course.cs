using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Courses;

[Table("courses")]
[Index(nameof(OrganizationId), nameof(Code), IsUnique = true)]
public sealed class Course
{
    [Column("id")] public Guid Id { get; set; }
    [Column("organization_id")] public Guid OrganizationId { get; set; }
    [Column("title"), MaxLength(160)] public required string Title { get; set; }
    [Column("code"), MaxLength(40)] public string? Code { get; set; }

    [Column("unpublished_at")] public DateTimeOffset? UnpublishedAt { get; set; }

    [ForeignKey(nameof(OrganizationId))]
    public Organization Organization { get; set; } = null!;

    // Call inside a transaction to serialize unpublishing with class creation and republishing.
    internal static Task<Course?> LockAsync(SafetyFirstDbContext db, Guid id, Guid organizationId, CancellationToken ct) =>
        db.Set<Course>().FromSql($"SELECT * FROM courses WHERE id = {id} AND organization_id = {organizationId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
}
