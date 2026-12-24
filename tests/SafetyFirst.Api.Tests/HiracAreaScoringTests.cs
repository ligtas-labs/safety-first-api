using System.Text.Json;
using SafetyFirst.Api.Features.Attempts;
using Xunit;

namespace SafetyFirst.Api.Tests;

public class HiracAreaScoringTests
{
    [Theory]
    [InlineData("3333333", false, true)]
    [InlineData("2333333", false, false)]
    [InlineData("1444444", false, false)]
    [InlineData("3334444", true, false)]
    [InlineData("3334444", false, true)]
    public void AppliesStageRequirementsIndependently(string ratings, bool missed, bool passes)
    {
        int[] correct = [0, 0, 3, 4, 5];
        var items = ratings.SelectMany((rating, area) => Enumerable.Range(0, 5)
            .Select(i => new HiracItemScore(area.ToString(), i < correct[rating - '0'] ? 1 : 0, 1,
                Essential: missed && area == 0 && i == 4)));
        var result = HiracAreaScoring.Calculate(items);
        Assert.Equal(passes, result.Passes);
        Assert.Equal(ratings.Sum(r => r - '0') / 7m, result.OverallRating);
    }

    [Fact]
    public void SyntheticWorkAtHeightKeepsInitialMissAfterCorrection()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hirac_work_at_height_proposed.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var payload = document.RootElement;
        var initial = payload.GetProperty("worksheets").GetProperty("initial");
        var revised = payload.GetProperty("worksheets").GetProperty("reassessment");
        var items = new List<HiracItemScore>();
        foreach (var hazard in payload.GetProperty("generatedHazardIds").EnumerateArray())
        {
            var id = hazard.GetString()!;
            var found = initial.GetProperty("drafts").TryGetProperty(id, out _);
            var corrected = revised.GetProperty("drafts").TryGetProperty(id, out _);
            // This fixture isolates the stage gate. Assume every recorded answer is correct.
            items.Add(new("hazard_identification", found ? 1 : 0, 1, Essential: id == "edge_bay"));
            items.Add(new("risk_assessment", found ? 1 : 0, 1));
            items.Add(new("protective_measures", found ? 1 : 0, 1));
            items.Add(new("reassessment", corrected ? 1 : 0, 1));
        }

        foreach (var area in new[] { "safety_planning", "emergency_preparedness", "documentation" })
            items.Add(new(area, 1, 1));

        var result = HiracAreaScoring.Calculate(items);
        Assert.False(result.Passes);
        Assert.Equal(25m / 7, result.OverallRating);
        Assert.Equal(4, result.AreaRatings["reassessment"]);
        foreach (var area in payload.GetProperty("localAssessment").GetProperty("area_ratings").EnumerateObject())
            Assert.Equal(area.Value.GetInt32(), result.AreaRatings[area.Name]);
    }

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
