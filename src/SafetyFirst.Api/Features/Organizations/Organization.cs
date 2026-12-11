using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Features.Identity;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Organizations;

[Table("organizations")]
public sealed class Organization
{
    [Column("created_at")] public DateTimeOffset CreatedAt { get; set; }
    [Column("id")] public Guid Id { get; set; }
    [Column("disabled_at")] public DateTimeOffset? DisabledAt { get; set; }
    [Column("join_code_prefix"), MaxLength(3)] public string? JoinCodePrefix { get; set; }
    [Column("name"), MaxLength(FieldLengths.OrganizationName)] public required string Name { get; set; }
    [Column("description"), MaxLength(FieldLengths.OrganizationDescription)] public required string Description { get; set; }
}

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

[Table("teacher_invitations")]
[Index(nameof(TokenHash), IsUnique = true)]
public sealed class TeacherInvitation
{
    [Column("sent_at")] public DateTimeOffset SentAt { get; set; }
    [Column("id")] public Guid Id { get; set; }
    [Column("organization_id"), ForeignKey(nameof(Organization))] public Guid OrganizationId { get; set; }
    [Column("email")] public required string Email { get; set; }
    [Column("token_hash")] public required string TokenHash { get; set; }
    [Column("expires_at")] public DateTimeOffset ExpiresAt { get; set; }
    [ConcurrencyCheck, Column("accepted_at")] public DateTimeOffset? AcceptedAt { get; set; }
    [Column("is_manager")] public bool IsManager { get; set; }
    [ConcurrencyCheck, Column("revoked_at")] public DateTimeOffset? RevokedAt { get; set; }
    [Column("replaces_moderator_id")] public Guid? ReplacesModeratorId { get; set; }
    [Column("delivery_failed_at")] public DateTimeOffset? DeliveryFailedAt { get; set; }
    public Organization Organization { get; set; } = null!;
}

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
