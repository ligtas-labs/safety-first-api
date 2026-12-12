using Microsoft.AspNetCore.Mvc;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class OrganizationMembersController
{
    [HttpPatch("~/api/organization/teachers/{userId:guid}/status")]
    public Task<IActionResult> SetTeacherStatus(Guid userId, SetTeacherStatusRequest input, CancellationToken ct) =>
        SetMemberStatus(userId, input.Disabled, true, ct);
}

public sealed record SetTeacherStatusRequest(bool Disabled);
