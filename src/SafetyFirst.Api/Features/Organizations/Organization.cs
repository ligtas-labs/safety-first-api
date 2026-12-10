using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Features.Identity;

namespace SafetyFirst.Api.Features.Organizations;

[Table("organizations")]
public sealed class Organization
{
    [Column("id")] public Guid Id { get; set; }
    [Column("disabled_at")] public DateTimeOffset? DisabledAt { get; set; }
    [Column("join_code_prefix"), MaxLength(3)] public string? JoinCodePrefix { get; set; }
    [Column("name"), MaxLength(160)] public required string Name { get; set; }
    [Column("description"), MaxLength(2000)] public required string Description { get; set; }
}

[Table("organization_memberships")]
public sealed class OrganizationMembership
{
    [Key, Column("user_id"), ForeignKey(nameof(User))] public Guid UserId { get; set; }
    [Column("organization_id"), ForeignKey(nameof(Organization))] public Guid OrganizationId { get; set; }
    [Column("is_manager")] public bool IsManager { get; set; }
    public UserAccount User { get; set; } = null!;
    public Organization Organization { get; set; } = null!;
}

[Table("teacher_invitations")]
[Index(nameof(TokenHash), IsUnique = true)]
public sealed class TeacherInvitation
{
    [Column("id")] public Guid Id { get; set; }
    [Column("organization_id"), ForeignKey(nameof(Organization))] public Guid OrganizationId { get; set; }
    [Column("email")] public required string Email { get; set; }
    [Column("token_hash")] public required string TokenHash { get; set; }
    [Column("expires_at")] public DateTimeOffset ExpiresAt { get; set; }
    [ConcurrencyCheck, Column("accepted_at")] public DateTimeOffset? AcceptedAt { get; set; }
    [Column("is_manager")] public bool IsManager { get; set; }
    [ConcurrencyCheck, Column("revoked_at")] public DateTimeOffset? RevokedAt { get; set; }
    [Column("delivery_failed_at")] public DateTimeOffset? DeliveryFailedAt { get; set; }
    public Organization Organization { get; set; } = null!;
}
