using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Common;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class TeacherInvitationsController
{
    [HttpGet("~/api/organization/manager-invitations")]
    public async Task<IActionResult> Catalog(CancellationToken ct,
        [FromQuery, Range(0, int.MaxValue)] int offset = 0,
        [FromQuery, Range(1, 50)] int limit = 10,
        [FromQuery, StringLength(FieldLengths.Search)] string? search = null,
        [FromQuery, RegularExpression("^(pending|accepted|expired|revoked)$")] string? status = null)
    {
        if (!User.IsSuperadmin(config)) return Forbid();
        var now = DateTimeOffset.UtcNow;
        var invitations = db.TeacherInvitations.Where(i => i.IsManager);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            invitations = invitations.Where(i => i.Email.ToLower().Contains(term)
                || i.Organization.Name.ToLower().Contains(term));
        }
        invitations = status switch
        {
            "accepted" => invitations.Where(i => i.AcceptedAt != null),
            "revoked" => invitations.Where(i => i.AcceptedAt == null && i.RevokedAt != null),
            "expired" => invitations.Where(i => i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt <= now),
            "pending" => invitations.Where(i => i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now),
            _ => invitations
        };
        var total = await invitations.CountAsync(ct);
        var items = await invitations.OrderByDescending(i => i.SentAt).ThenBy(i => i.Id)
            .Skip(offset).Take(limit).Select(i => new GetInvitationCatalogResponse(i.Id,
                i.Email,
                i.SentAt,
                i.ExpiresAt,
                i.OrganizationId,
                i.ReplacesModeratorId,
                i.Organization.Name,
                i.Organization.DisabledAt != null,
                i.DeliveryFailedAt != null,
                i.AcceptedAt != null ? "accepted" : i.RevokedAt != null ? "revoked"
                    : i.ExpiresAt <= now ? "expired" : "pending")).ToListAsync(ct);
        return Ok(new PagedResult<GetInvitationCatalogResponse>(items, total, offset, limit));
    }
}

public sealed record GetInvitationCatalogResponse(
    Guid Id,
    string Email,
    DateTimeOffset SentAt,
    DateTimeOffset ExpiresAt,
    Guid OrganizationId,
    Guid? ReplacesModeratorId,
    string OrganizationName,
    bool OrganizationDisabled,
    bool DeliveryFailed,
    string Status);
