namespace SafetyFirst.Api.Features.Attempts;

public record AttemptSummaryResponse(
    Guid AttemptId,
    Guid ClientAttemptId,
    string ModuleCode,
    string ModuleTitle,
    string ScenarioVariantCode,
    int ScenarioVersionNo,
    string Kind,
    Guid? RetryOfId,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt,
    DateTimeOffset ReceivedAt,
    decimal OverallRating,
    string PassOrRetry);

public sealed record GradeSummary(Guid AttemptId, decimal OverallRating, string PassOrRetry);
public sealed record CaseProgress(string ModuleCode, string ModuleTitle, int GuidedCount,
    GradeSummary? Baseline, GradeSummary? Latest, GradeSummary? Best);
public sealed record AttemptPageResponse(AttemptSummaryResponse[] Items, int Total, int Offset, int Limit, CaseProgress[] Progress);
