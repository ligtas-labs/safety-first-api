using System.Text.Json;

namespace SafetyFirst.Api.Features.Attempts;

public sealed record HiracCriterionScore(string Id, string Area, int? Earned, int Possible);

/// <summary>Scores the submitted snapshots against the pinned case criteria.</summary>
public static class HiracRubric
{
    public static IReadOnlyList<HiracCriterionScore> Evaluate(JsonElement rubric, JsonElement worksheets)
    {
        var scores = new List<HiracCriterionScore>();
        foreach (var criterion in rubric.EnumerateArray())
        {
            var type = RequiredString(criterion, "type");
            var worksheet = worksheets.GetProperty(RequiredString(criterion, "stage"));
            var identified = Strings(worksheet.GetProperty("identified")).ToHashSet(StringComparer.Ordinal);
            var earned = type == "priority"
                ? ScorePriority(criterion, worksheet, identified)
                : ScoreHazard(criterion, worksheet, identified, type);
            scores.Add(new(
                RequiredString(criterion, "id"),
                RequiredString(criterion, "area"),
                earned,
                type == "choice" ? 3 : 1));
        }

        return scores;
    }

    private static int ScoreHazard(JsonElement criterion, JsonElement worksheet, HashSet<string> identified, string type)
    {
        if (type is not ("discovery" or "choice" or "set"))
            throw new ArgumentException($"Unknown HIRAC criterion type '{type}'.", nameof(criterion));

        var hazard = RequiredString(criterion, "hazard");
        if (!identified.Contains(hazard))
            return 0;
        if (type == "discovery")
            return 1;

        var drafts = worksheet.GetProperty("drafts");
        if (!drafts.TryGetProperty(hazard, out var draft)
            || !draft.TryGetProperty(RequiredString(criterion, "field"), out var answer)
            || answer.ValueKind == JsonValueKind.Null)
            return 0;

        if (type == "set")
        {
            if (answer.ValueKind != JsonValueKind.Array)
                return 0;
            var selected = Strings(answer).ToHashSet(StringComparer.Ordinal);
            return criterion.GetProperty("sets").EnumerateArray().Any(set => selected.SetEquals(Strings(set))) ? 1 : 0;
        }

        var key = answer.ValueKind switch
        {
            JsonValueKind.String => answer.GetString(),
            JsonValueKind.Number when answer.TryGetInt32(out var rating) =>
                rating.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => null
        };
        if (key is null || !criterion.GetProperty("scores").TryGetProperty(key, out var value))
            return 0;

        var earned = value.GetInt32();
        return earned is >= 1 and <= 3
            ? earned
            : throw new ArgumentException("A scored HIRAC option requires 1 to 3 points.", nameof(criterion));
    }

    private static int? ScorePriority(JsonElement criterion, JsonElement worksheet, HashSet<string> identified)
    {
        if (identified.Count < 2)
            return null;

        var order = Strings(worksheet.GetProperty("order")).ToList();
        if (order.Count != identified.Count || !identified.SetEquals(order))
            return 0;

        foreach (var pair in criterion.GetProperty("before").EnumerateArray())
        {
            var first = pair[0].GetString()!;
            var second = pair[1].GetString()!;
            if (identified.Contains(first) && identified.Contains(second) && order.IndexOf(first) >= order.IndexOf(second))
                return 0;
        }
        return 1;
    }

    private static IEnumerable<string> Strings(JsonElement array) =>
        array.EnumerateArray().Select(item => item.GetString()!);

    private static string RequiredString(JsonElement element, string key) =>
        element.GetProperty(key).GetString()
        ?? throw new ArgumentException($"HIRAC criterion requires {key}.", nameof(element));
}
