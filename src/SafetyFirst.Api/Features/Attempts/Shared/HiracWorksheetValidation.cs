using System.Globalization;
using System.Text.Json;

namespace SafetyFirst.Api.Features.Attempts;

// Rules are supplied by the pinned case version. Values are stable answer IDs or scale values.
public sealed record HiracAnswerField(
    IReadOnlyCollection<string> Options,
    bool Multiple = false,
    string? DependsOnField = null,
    IReadOnlyDictionary<string, IReadOnlyCollection<string>>? OptionsByValue = null);

public static class HiracWorksheetValidation
{
    public static string? Validate(
        JsonElement worksheets,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, HiracAnswerField>> initialHazards,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, HiracAnswerField>> reassessmentHazards)
    {
        if (worksheets.ValueKind != JsonValueKind.Object
            || !worksheets.TryGetProperty("initial", out var initial)
            || !worksheets.TryGetProperty("reassessment", out var reassessment))
            return "missing_stage";

        if (!HasOnlyUniqueProperties(worksheets, ["initial", "reassessment"]))
            return "invalid_worksheets";

        return ValidateStage(initial, initialHazards, allowEmpty: false)
            ?? ValidateStage(reassessment, reassessmentHazards, allowEmpty: true);
    }

    private static string? ValidateStage(
        JsonElement worksheet,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, HiracAnswerField>> hazards,
        bool allowEmpty)
    {
        if (worksheet.ValueKind != JsonValueKind.Object
            || !worksheet.TryGetProperty("identified", out var identified)
            || !ReadUniqueStrings(identified, out var identifiedIds)
            || !worksheet.TryGetProperty("drafts", out var drafts)
            || drafts.ValueKind != JsonValueKind.Object)
            return "invalid_stage";

        if (!HasOnlyUniqueProperties(worksheet, ["identified", "order", "drafts"]))
            return "invalid_stage";

        if (!allowEmpty && identifiedIds.Count == 0)
            return "initial_requires_hazard";

        if (!worksheet.TryGetProperty("order", out var order)
            || !ReadUniqueStrings(order, out var orderIds)
            || !orderIds.SetEquals(identifiedIds))
            return "invalid_priority";

        var draftIds = drafts.EnumerateObject().Select(draft => draft.Name).ToArray();
        if (draftIds.Length != identifiedIds.Count || !identifiedIds.SetEquals(draftIds))
            return "invalid_drafts";

        foreach (var id in identifiedIds)
        {
            if (!hazards.TryGetValue(id, out var hazard))
                return "invalid_hazard";
            var draft = drafts.GetProperty(id);
            if (draft.ValueKind != JsonValueKind.Object
                || draft.EnumerateObject().GroupBy(field => field.Name, StringComparer.Ordinal).Any(group => group.Count() > 1))
                return "invalid_drafts";

            if (draft.EnumerateObject().Any(field => field.Name != "hazard_id" && !hazard.ContainsKey(field.Name)))
                return "invalid_answer_field";
            if (draft.TryGetProperty("hazard_id", out var hazardId)
                && (hazardId.ValueKind != JsonValueKind.String || hazardId.GetString() != id))
                return "invalid_hazard";

            foreach (var (name, field) in hazard)
            {
                var options = field.Options;
                if (field.DependsOnField is { } dependency)
                {
                    var selected = draft.TryGetProperty(dependency, out var parent) ? ReadOption(parent) : null;
                    if (selected is null || field.OptionsByValue is null
                        || !field.OptionsByValue.TryGetValue(selected, out options))
                        options = [];
                }
                if (options.Count == 0)
                    continue;
                if (!draft.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
                    return "incomplete_answer";
                if (field.Multiple)
                {
                    if (!ReadUniqueStrings(value, out var selected))
                        return "invalid_answer";
                    if (selected.Count == 0)
                        return "incomplete_answer";
                    if (!selected.All(option => options.Contains(option, StringComparer.Ordinal)))
                        return "invalid_answer";
                }
                else if (ReadOption(value) is not { } option || !options.Contains(option, StringComparer.Ordinal))
                    return "invalid_answer";
            }
        }
        return null;
    }

    private static bool HasOnlyUniqueProperties(JsonElement value, IReadOnlyCollection<string> allowed)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        return value.EnumerateObject().All(property => allowed.Contains(property.Name, StringComparer.Ordinal)
            && names.Add(property.Name));
    }

    private static bool ReadUniqueStrings(JsonElement array, out HashSet<string> values)
    {
        values = new HashSet<string>(StringComparer.Ordinal);
        if (array.ValueKind != JsonValueKind.Array)
            return false;
        foreach (var value in array.EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 } id || !values.Add(id))
                return false;
        }
        return true;
    }

    private static string? ReadOption(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number when value.TryGetInt32(out var rating) => rating.ToString(CultureInfo.InvariantCulture),
        _ => null
    };
}
