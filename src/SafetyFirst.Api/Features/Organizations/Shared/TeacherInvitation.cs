using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Organizations;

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
