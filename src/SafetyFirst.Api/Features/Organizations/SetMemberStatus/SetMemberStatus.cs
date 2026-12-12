using Microsoft.AspNetCore.Mvc;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class OrganizationMembersController
{
    [HttpPatch("{userId:guid}/status")]
    public Task<IActionResult> SetStatus(Guid userId, SetMemberStatusRequest input, CancellationToken ct) =>
        SetMemberStatus(userId, input.Disabled, false, ct);
}

public sealed record SetMemberStatusRequest(bool Disabled);
