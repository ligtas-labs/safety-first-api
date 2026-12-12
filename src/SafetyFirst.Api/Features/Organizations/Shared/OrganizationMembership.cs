using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SafetyFirst.Api.Features.Identity;

namespace SafetyFirst.Api.Features.Organizations;

[Table("organization_memberships")]
public sealed class OrganizationMembership
{
    [Column("joined_at")] public DateTimeOffset JoinedAt { get; set; }
    [Key, Column("user_id"), ForeignKey(nameof(User))] public Guid UserId { get; set; }
    [Column("organization_id"), ForeignKey(nameof(Organization))] public Guid OrganizationId { get; set; }
    [Column("is_manager")] public bool IsManager { get; set; }
    [Column("suspended_at")] public DateTimeOffset? SuspendedAt { get; set; }
    public UserAccount User { get; set; } = null!;
    public Organization Organization { get; set; } = null!;
}
