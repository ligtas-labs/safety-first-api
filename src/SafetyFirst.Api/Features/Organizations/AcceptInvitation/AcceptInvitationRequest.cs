using System.ComponentModel.DataAnnotations;

namespace SafetyFirst.Api.Features.Organizations;

public sealed record AcceptInvitationRequest([Required, StringLength(64, MinimumLength = 64)] string Token);
