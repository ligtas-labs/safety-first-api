using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Content;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Attempts;

internal static class AttemptHistory
{
    public const string Prefix = "api/attempts";
    public const string Snapshot = "hirac_worksheet_snapshot";

    public static Task<Guid?> GetLearnerIdAsync(SafetyFirstDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
        db.CallerMembership(user).Where(member => member.User.Role == "student")
            .Select(member => (Guid?)member.UserId).SingleOrDefaultAsync(ct);

    public static IQueryable<AttemptSummaryResponse> ForLearner(SafetyFirstDbContext db, Guid learnerId, Guid? attemptId = null) =>
        from attempt in db.Set<Attempt>().AsNoTracking()
        where attempt.LearnerId == learnerId && attempt.ValidationStatus == "accepted"
        where attemptId == null || attempt.Id == attemptId
        join result in db.Set<AssessmentResult>() on attempt.Id equals result.AttemptId
        join scenario in db.Set<ScenarioVersion>() on attempt.ScenarioVersionId equals scenario.Id
        join module in db.Set<LearningModule>() on scenario.ModuleId equals module.Id
        orderby attempt.CompletedAt descending, attempt.Id descending
        select new AttemptSummaryResponse(
            attempt.Id, attempt.ClientAttemptId, module.Code, module.Title,
            scenario.VariantCode, scenario.VersionNo, attempt.Kind, attempt.RetryOfId,
            attempt.StartedAt, attempt.CompletedAt, attempt.ReceivedAt, result.OverallRating, result.PassOrRetry);
}

public sealed record AttemptError(string Code);
