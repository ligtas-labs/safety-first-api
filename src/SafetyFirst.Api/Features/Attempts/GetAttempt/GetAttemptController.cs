using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Data;

namespace SafetyFirst.Api.Features.Attempts;

[Authorize, ApiController, Route(AttemptHistory.Prefix)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class GetAttemptController(SafetyFirstDbContext db) : ControllerBase
{
    [HttpGet("{attemptId:guid}")]
    [ProducesResponseType(404)]
    [ProducesResponseType<AttemptError>(500)]
    [ProducesResponseType<AttemptDetailResponse>(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<ActionResult<AttemptDetailResponse>> GetAsync(
        [FromRoute] GetAttemptRequest request, CancellationToken ct)
    {
        if (await AttemptHistory.GetLearnerIdAsync(db, User, ct) is not { } learner)
            return Forbid();

        var summary = await AttemptHistory.ForLearner(db, learner, request.AttemptId)
            .SingleOrDefaultAsync(ct);
        if (summary is null)
            return NotFound();

        var snapshots = await db.Set<AttemptEvent>().AsNoTracking()
            .Where(e => e.AttemptId == summary.AttemptId && e.EventType == AttemptHistory.Snapshot)
            .Select(e => e.Payload).Take(2).ToArrayAsync(ct);
        if (snapshots.Length != 1 || snapshots[0].ValueKind != JsonValueKind.Object
            || !snapshots[0].TryGetProperty("Worksheets", out var worksheets)
            || !snapshots[0].TryGetProperty("assessment", out var assessment)
            || worksheets.ValueKind != JsonValueKind.Object
            || assessment.ValueKind != JsonValueKind.Object)
            return StatusCode(500, new AttemptError("attempt_evidence_unavailable"));

        return new AttemptDetailResponse(summary, worksheets, assessment);
    }
}
