using System.Text.Json;

namespace SafetyFirst.Api.Features.Attempts;

public sealed record AttemptDetailResponse : AttemptSummaryResponse
{
    public AttemptDetailResponse(AttemptSummaryResponse summary, JsonElement worksheets, JsonElement assessment)
        : base(summary)
    {
        Worksheets = worksheets;
        Assessment = assessment;
    }

    public JsonElement Worksheets { get; }
    public JsonElement Assessment { get; }
}
