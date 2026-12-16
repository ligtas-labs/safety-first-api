using System.Text.Json;
using SafetyFirst.Api.Features.Attempts;
using Xunit;

namespace SafetyFirst.Api.Tests;

public class HiracRubricTests
{
    [Fact]
    public void EvaluatesSharedWorksheetAnswers()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hirac_rubric.json");
        using var fixture = JsonDocument.Parse(File.ReadAllText(path));
        var rubric = fixture.RootElement.GetProperty("rubric");
        foreach (var example in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            var result = HiracRubric.Evaluate(rubric, example.GetProperty("worksheets"));
            var expected = example.GetProperty("expected").EnumerateArray()
                .Select(item => item.ValueKind == JsonValueKind.Null ? (int?)null : item.GetInt32());
            Assert.Equal(expected, result.Select(item => item.Earned));
        }
    }
}
