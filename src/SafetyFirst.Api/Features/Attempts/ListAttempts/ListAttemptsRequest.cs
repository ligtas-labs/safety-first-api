namespace SafetyFirst.Api.Features.Attempts;

public sealed record ListAttemptsRequest(int Offset = 0, int Limit = 10);
