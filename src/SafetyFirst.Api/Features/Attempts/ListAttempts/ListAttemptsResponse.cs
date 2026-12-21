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
