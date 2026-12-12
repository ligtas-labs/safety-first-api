using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Identity;

public sealed partial class AccountController
{
    [HttpPatch]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(415)]
    public async Task<IActionResult> Update(UpdateProfileRequest input, CancellationToken ct)
    {
        if (!Verified) return Forbid();
        var updated = await Caller.Where(u => u.DisabledAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.DisplayName, input.DisplayName.Trim()), ct);
        if (updated == 0) return Forbid();
        return await Current(ct);
    }
}
