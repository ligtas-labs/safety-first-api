using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Features.Identity;

namespace SafetyFirst.Api.Features.Organizations;

[Table("teacher_join_requests")]
[PrimaryKey(nameof(OrganizationId), nameof(UserId))]
public sealed class TeacherJoinRequest
{
    [Column("requested_at")] public DateTimeOffset RequestedAt { get; set; }
    [Column("organization_id"), ForeignKey(nameof(Organization))] public Guid OrganizationId { get; set; }
    [Column("user_id"), ForeignKey(nameof(User))] public Guid UserId { get; set; }
    [Column("status"), MaxLength(16), ConcurrencyCheck] public string Status { get; set; } = "pending";
    public Organization Organization { get; set; } = null!;
    public UserAccount User { get; set; } = null!;
}
