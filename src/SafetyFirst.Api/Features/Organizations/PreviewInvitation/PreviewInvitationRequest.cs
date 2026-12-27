using System.ComponentModel.DataAnnotations;

namespace SafetyFirst.Api.Features.Organizations;

public sealed record PreviewInvitationRequest([Required, StringLength(64, MinimumLength = 64)] string Token);
