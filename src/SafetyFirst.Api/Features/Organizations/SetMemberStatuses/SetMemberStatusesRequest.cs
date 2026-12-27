using System.ComponentModel.DataAnnotations;

namespace SafetyFirst.Api.Features.Organizations;

public sealed record SetMemberStatusesRequest([Required, MinLength(1), MaxLength(50)] Guid[] UserIds, bool Disabled);
