namespace SafetyFirst.Api.Features.Attempts;

public sealed record HiracItemScore(string Area, int Earned, int Possible, bool Essential = false);

public sealed record HiracAssessmentScore(
    IReadOnlyDictionary<string, int> AreaRatings,
    IReadOnlyDictionary<string, decimal> AreaPercentages,
    IReadOnlyDictionary<string, int> AreaCounts,
    IReadOnlyDictionary<string, decimal> AreaPoints,
    decimal OverallRating,
    bool Passes);

public static class HiracAreaScoring
{
    public static HiracAssessmentScore Calculate(IEnumerable<HiracItemScore> applicableItems)
    {
        var ratings = new Dictionary<string, int>(StringComparer.Ordinal);
        var percentages = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var points = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var essentialsMet = true;
        foreach (var area in applicableItems.GroupBy(item => item.Area, StringComparer.Ordinal))
        {
            // Both supported maxima divide evenly into three units per item.
            essentialsMet &= area.All(item => !item.Essential || item.Earned == item.Possible);
            long maximum = 3L * area.Count();
            long earned = area.Sum(EarnedUnits);
            counts.Add(area.Key, area.Count());
            points.Add(area.Key, earned / 3m);
            percentages.Add(area.Key, 100m * earned / maximum);
            ratings.Add(area.Key, earned == maximum ? 4
                : earned * 5 >= maximum * 4 ? 3
                : earned * 5 >= maximum * 3 ? 2
                : 1);
        }

        if (ratings.Count == 0)
            throw new ArgumentException("At least one applicable item is required.", nameof(applicableItems));

        var total = ratings.Values.Sum();
        return new HiracAssessmentScore(
            ratings,
            percentages,
            counts,
            points,
            (decimal)total / ratings.Count,
            essentialsMet && total >= 3L * ratings.Count && ratings.Values.All(rating => rating >= 2));
    }

    private static long EarnedUnits(HiracItemScore item)
    {
        if (string.IsNullOrWhiteSpace(item.Area) || item.Possible is not (1 or 3)
            || item.Earned < 0 || item.Earned > item.Possible)
            throw new ArgumentException("Invalid applicable HIRAC item.", nameof(item));

        return item.Earned * (3 / item.Possible);
    }
}
