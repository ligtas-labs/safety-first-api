using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Features.Content;
using SafetyFirst.Api.Data;

namespace SafetyFirst.Api.Features.Attempts;

[Authorize, ApiController, Route(AttemptHistory.Prefix)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ListAttemptsController(SafetyFirstDbContext db) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<AttemptError>(400)]
    [ProducesResponseType<AttemptPageResponse>(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<ActionResult<AttemptPageResponse>> ListAsync(
        [FromQuery] ListAttemptsRequest request, CancellationToken ct)
    {
        if (await AttemptHistory.GetLearnerIdAsync(db, User, ct) is not { } learner)
            return Forbid();

        if (request.Offset < 0 || request.Limit is < 1 or > 50)
            return BadRequest(new AttemptError("invalid_pagination"));

        var query = AttemptHistory.ForLearner(db, learner);
        var total = await query.CountAsync(ct);
        var items = await query.Skip(request.Offset).Take(request.Limit).ToArrayAsync(ct);
        var progress = await (
            from attempt in db.Set<Attempt>().AsNoTracking()
            where attempt.LearnerId == learner && attempt.ValidationStatus == "accepted"
            join scenario in db.Set<ScenarioVersion>() on attempt.ScenarioVersionId equals scenario.Id
            join module in db.Set<LearningModule>() on scenario.ModuleId equals module.Id
            join grade in db.Set<AssessmentResult>() on attempt.Id equals grade.AttemptId into grades
            from grade in grades.DefaultIfEmpty()
            where grade != null || attempt.Kind == "guided"
            group new { attempt, grade } by new { module.Code, module.Title } into rows
            select new CaseProgress(rows.Key.Code, rows.Key.Title,
                rows.Count(x => x.attempt.Kind == "guided"),
                rows.Where(x => x.attempt.Kind == "initial").OrderBy(x => x.attempt.CompletedAt).ThenBy(x => x.attempt.Id)
                    .Select(x => new GradeSummary(x.attempt.Id, x.grade.OverallRating, x.grade.PassOrRetry)).FirstOrDefault(),
                rows.Where(x => x.attempt.Kind != "guided").OrderByDescending(x => x.attempt.CompletedAt).ThenByDescending(x => x.attempt.Id)
                    .Select(x => new GradeSummary(x.attempt.Id, x.grade.OverallRating, x.grade.PassOrRetry)).FirstOrDefault(),
                rows.Where(x => x.attempt.Kind != "guided").OrderByDescending(x => x.grade.PassOrRetry == "pass")
                    .ThenByDescending(x => x.grade.OverallRating).ThenByDescending(x => x.attempt.CompletedAt).ThenByDescending(x => x.attempt.Id)
                    .Select(x => new GradeSummary(x.attempt.Id, x.grade.OverallRating, x.grade.PassOrRetry)).FirstOrDefault()))
            .ToArrayAsync(ct);
        return new AttemptPageResponse(items, total, request.Offset, request.Limit, progress);
    }
}
