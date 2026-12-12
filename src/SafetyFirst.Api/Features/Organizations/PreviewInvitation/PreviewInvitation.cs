using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class TeacherInvitationsController
{
    [AllowAnonymous]
    [HttpPost("preview")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Preview(PreviewInvitationRequest input, CancellationToken ct)
    {
        var digest = Hash(input.Token);
        var now = DateTimeOffset.UtcNow;
        var preview = await db.TeacherInvitations.AsNoTracking()
            .Where(i => i.TokenHash == digest && i.Organization.DisabledAt == null && i.RevokedAt == null
                && i.ExpiresAt > now && i.DeliveryFailedAt == null)
            .Select(i => new PreviewInvitationResponse(i.Email,
                i.Organization.Name,
                i.IsManager ? "Organization Moderator" : "Teacher",
                i.AcceptedAt != null))
            .SingleOrDefaultAsync(ct);
        return preview is null ? NotFound() : Ok(preview);
    }
}

public sealed record PreviewInvitationRequest([Required, StringLength(64, MinimumLength = 64)] string Token);

public sealed record PreviewInvitationResponse(string Email, string OrganizationName, string Role, bool Accepted);
