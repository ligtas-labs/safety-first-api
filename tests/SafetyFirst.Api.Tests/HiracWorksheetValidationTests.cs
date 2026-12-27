using System.Text.Json;
using SafetyFirst.Api.Features.Attempts;
using Xunit;

namespace SafetyFirst.Api.Tests;

public class HiracWorksheetValidationTests
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, HiracAnswerField>> Hazards =
        new Dictionary<string, IReadOnlyDictionary<string, HiracAnswerField>>
        {
            ["cable"] = new Dictionary<string, HiracAnswerField>
            {
                ["likelihood_id"] = new(["1", "2", "3", "4", "5"]),
                ["exposed_group_ids"] = new(["workers", "visitors"], Multiple: true),
                ["control_reason_id"] = new(["reason_a", "reason_b", "reason_c"])
            }
        };

    [Theory]
    [InlineData("obsolete", "true", "invalid_answer_field")]
    [InlineData("likelihod_id", "3", "invalid_answer_field")]
    [InlineData("hazard_id", "\"other\"", "invalid_hazard")]
    [InlineData("hazard_id", "\"cable\"", null)]
    public void ValidatesSubmittedFieldNamesAndMetadata(string name, string value, string? error)
    {
        var draft = JsonSerializer.Deserialize<Dictionary<string, object?>>("""{"likelihood_id":5,"exposed_group_ids":["workers"],"control_reason_id":"reason_a"}""")!;
        draft[name] = JsonSerializer.Deserialize<JsonElement>(value);
        var stage = new { identified = new[] { "cable" }, order = new[] { "cable" }, drafts = new Dictionary<string, object> { ["cable"] = draft } };
        var empty = new { identified = Array.Empty<string>(), order = Array.Empty<string>(), drafts = new { } };
        Assert.Equal(error, HiracWorksheetValidation.Validate(JsonSerializer.SerializeToElement(new { initial = stage, reassessment = empty }), Hazards, Hazards));
        if (error is not null)
            Assert.Equal(error, HiracWorksheetValidation.Validate(JsonSerializer.SerializeToElement(new { initial = new { identified = new[] { "cable" }, order = new[] { "cable" }, drafts = new Dictionary<string, object> { ["cable"] = new { likelihood_id = 5, exposed_group_ids = new[] { "workers" }, control_reason_id = "reason_a" } } }, reassessment = stage }), Hazards, Hazards));
    }

    [Fact]
    public void AcceptsAnExplicitlySubmittedEmptyReassessment()
    {
        using var input = JsonDocument.Parse("""
            {"initial":{"identified":["cable"],"order":["cable"],"drafts":{"cable":{
                "likelihood_id":5,"exposed_group_ids":["workers"],"control_reason_id":"reason_b"
            }}},"reassessment":{"identified":[],"order":[],"drafts":{}}}
            """);
        Assert.Null(HiracWorksheetValidation.Validate(input.RootElement, Hazards, Hazards));
    }

    [Theory]
    [InlineData("""{"initial":{"identified":[],"order":[],"drafts":{}},"reassessment":{"identified":[],"order":[],"drafts":{}}}""", "initial_requires_hazard")]
    [InlineData("""{"initial":{"identified":["cable"],"order":["cable"],"drafts":{"cable":{"likelihood_id":5,"exposed_group_ids":["workers"]}}},"reassessment":{"identified":[],"order":[],"drafts":{}}}""", "incomplete_answer")]
    [InlineData("""{"initial":{"identified":["cable"],"order":["cable"],"drafts":{"cable":{"likelihood_id":7,"exposed_group_ids":["workers"],"control_reason_id":"reason_a"}}},"reassessment":{"identified":[],"order":[],"drafts":{}}}""", "invalid_answer")]
    [InlineData("""{"initial":{"identified":["cable"],"order":[],"drafts":{"cable":{}}},"reassessment":{"identified":[],"order":[],"drafts":{}}}""", "invalid_priority")]
    [InlineData("""{"initial":{}}""", "missing_stage")]
    public void RejectsInvalidWorksheetEvidence(string json, string error)
    {
        using var input = JsonDocument.Parse(json);
        Assert.Equal(error, HiracWorksheetValidation.Validate(input.RootElement, Hazards, Hazards));
    }
}
