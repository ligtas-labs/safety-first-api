using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Classes;

[Table("courses")]
[Index(nameof(OrganizationId), nameof(Code), IsUnique = true)]
public sealed class Course
{
    [Column("id")] public Guid Id { get; set; }
    [Column("organization_id")] public Guid OrganizationId { get; set; }
    [Column("title"), MaxLength(160)] public required string Title { get; set; }
    [Column("code"), MaxLength(40)] public string? Code { get; set; }

    [ForeignKey(nameof(OrganizationId))]
    public Organization Organization { get; set; } = null!;
}
