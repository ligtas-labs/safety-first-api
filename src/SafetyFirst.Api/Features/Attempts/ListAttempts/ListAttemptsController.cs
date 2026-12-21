using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Common;
using SafetyFirst.Api.Data;

namespace SafetyFirst.Api.Features.Attempts;

[Authorize, ApiController, Route(AttemptHistory.Prefix)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ListAttemptsController(SafetyFirstDbContext db) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<AttemptError>(400)]
    [ProducesResponseType<PagedResult<AttemptSummaryResponse>>(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<ActionResult<PagedResult<AttemptSummaryResponse>>> ListAsync(
        [FromQuery] ListAttemptsRequest request, CancellationToken ct)
    {
        if (await AttemptHistory.GetLearnerIdAsync(db, User, ct) is not { } learner)
            return Forbid();

        if (request.Offset < 0 || request.Limit is < 1 or > 50)
            return BadRequest(new AttemptError("invalid_pagination"));

        var query = AttemptHistory.ForLearner(db, learner);
        var total = await query.CountAsync(ct);
        var items = await query.Skip(request.Offset).Take(request.Limit).ToArrayAsync(ct);
        return new PagedResult<AttemptSummaryResponse>(items, total, request.Offset, request.Limit);
    }
}
