namespace SafetyFirst.Api.Features.Attempts;

public sealed record HiracItemScore(string Area, int Earned, int Possible);

public sealed record HiracAssessmentScore(
    IReadOnlyDictionary<string, int> AreaRatings,
    decimal OverallRating,
    bool Passes);

public static class HiracAreaScoring
{
    public static HiracAssessmentScore Calculate(IEnumerable<HiracItemScore> applicableItems)
    {
        var ratings = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var area in applicableItems.GroupBy(item => item.Area, StringComparer.Ordinal))
        {
            // Both supported maxima divide evenly into three units per item.
            long maximum = 3L * area.Count();
            long earned = area.Sum(EarnedUnits);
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
            (decimal)total / ratings.Count,
            total >= 3L * ratings.Count && ratings.Values.All(rating => rating >= 2));
    }

    private static long EarnedUnits(HiracItemScore item)
    {
        if (string.IsNullOrWhiteSpace(item.Area) || item.Possible is not (1 or 3)
            || item.Earned < 0 || item.Earned > item.Possible)
            throw new ArgumentException("Invalid applicable HIRAC item.", nameof(item));

        return item.Earned * (3 / item.Possible);
    }
}
