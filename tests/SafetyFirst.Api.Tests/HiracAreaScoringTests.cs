using System.Text.Json;
using SafetyFirst.Api.Features.Attempts;
using Xunit;

namespace SafetyFirst.Api.Tests;

public class HiracAreaScoringTests
{
    [Fact]
    public void CalculatesSharedRubricExamples()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hirac_scoring.json");
        using var fixture = JsonDocument.Parse(File.ReadAllText(path));
        var examples = fixture.RootElement.GetProperty("cases");
        Assert.NotEqual(0, examples.GetArrayLength());

        foreach (var example in examples.EnumerateArray())
        {
            var items = example.GetProperty("items").EnumerateArray().Select(item => new HiracItemScore(
                item.GetProperty("area").GetString()!,
                item.GetProperty("earned").GetInt32(),
                item.GetProperty("possible").GetInt32()));
            var result = HiracAreaScoring.Calculate(items);
            var expected = example.GetProperty("areaRatings").EnumerateObject().ToArray();
            Assert.Equal(expected.Length, result.AreaRatings.Count);
            foreach (var area in expected)
                Assert.Equal(area.Value.GetInt32(), result.AreaRatings[area.Name]);
            Assert.Equal(example.GetProperty("overallRating").GetDecimal(), result.OverallRating);
            Assert.Equal(example.GetProperty("passes").GetBoolean(), result.Passes);
        }
    }

    [Fact]
    public void EmptyRubricCannotProduceAResult()
    {
        Assert.Throws<ArgumentException>(() => HiracAreaScoring.Calculate([]));
    }
}
