using System.Text.Json;

namespace SafetyFirst.Api.Features.Attempts;

internal static class HotWorkAssessment
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly JsonElement Definition = Load();
    private static readonly Dictionary<string, IReadOnlyDictionary<string, HiracAnswerField>> Initial = ReadStage("initial");
    private static readonly Dictionary<string, IReadOnlyDictionary<string, HiracAnswerField>> Reassessment = ReadStage("reassessment");

    public static string ModuleCode => Definition.GetProperty("moduleCode").GetString()!;
    public static string CaseVersionId => Definition.GetProperty("caseVersionId").GetString()!;
    public static string ReassessmentVersionId => Definition.GetProperty("reassessmentVersionId").GetString()!;
    public static string RubricVersionId => Definition.GetProperty("rubricVersionId").GetString()!;

    public static string? Validate(JsonElement worksheets) =>
        HiracWorksheetValidation.Validate(worksheets, Initial, Reassessment);

    public static JsonElement Grade(JsonElement worksheets)
    {
        var criteria = Definition.GetProperty("criteria");
        var items = HiracRubric.Evaluate(criteria, worksheets);
        var area = HiracAreaScoring.Calculate(items.Where(item => item.Earned.HasValue)
            .Select(item => new HiracItemScore(item.Area, item.Earned!.Value, item.Possible)));
        var feedback = items.Select((item, index) => Feedback(item, criteria[index], worksheets));
        return JsonSerializer.SerializeToElement(new
        {
            area_ratings = area.AreaRatings,
            area_percentages = area.AreaPercentages,
            area_counts = area.AreaCounts,
            area_points = area.AreaPoints,
            unmet_conditions = new
            {
                overall_below_three = area.OverallRating < 3,
                areas = area.AreaRatings.Where(pair => pair.Value < 2).Select(pair => pair.Key)
            },
            overall_rating = area.OverallRating,
            passes = area.Passes,
            status = "confirmed",
            items = feedback
        });
    }

    private static Dictionary<string, object?> Feedback(
        HiracCriterionScore item, JsonElement criterion, JsonElement worksheets)
    {
        var stage = criterion.GetProperty("stage").GetString()!;
        var sheet = worksheets.GetProperty(stage);
        var details = new Dictionary<string, object?>
        {
            ["stage"] = stage,
            ["area"] = item.Area,
            ["label"] = criterion.GetProperty("label").GetString(),
            ["earned"] = item.Earned,
            ["possible"] = item.Possible
        };
        if (!criterion.TryGetProperty("hazard", out var hazardValue))
        {
            details["id"] = item.Id;
            details["feedback"] = item.Earned is null
                ? "Priority comparison does not apply."
                : criterion.GetProperty("feedback").GetString();
            return details;
        }

        var hazard = hazardValue.GetString()!;
        if (!sheet.GetProperty("identified").EnumerateArray().Any(id => id.GetString() == hazard))
        {
            details["feedback"] = "Missed hazard.";
            return details;
        }

        details["id"] = item.Id;
        details["hazard"] = hazard;
        if (!criterion.TryGetProperty("field", out var fieldValue))
        {
            details["feedback"] = "You recorded this hazard.";
            return details;
        }
        var field = fieldValue.GetString()!;
        details["field"] = field;
        var draft = sheet.GetProperty("drafts").GetProperty(hazard);
        if (!draft.TryGetProperty(field, out var answer))
            return details;

        if (criterion.TryGetProperty("group_feedback", out var groups))
        {
            var selected = answer.EnumerateArray().Select(value => value.GetString()).ToHashSet();
            var expected = criterion.GetProperty("sets")[0].EnumerateArray().Select(value => value.GetString()).ToHashSet();
            details["feedback"] = string.Join(" ", groups.EnumerateObject()
                .Where(group => selected.Contains(group.Name) || expected.Contains(group.Name))
                .Select(group => group.Value[selected.Contains(group.Name) ? 0 : 1].GetString()));
        }
        else if (criterion.TryGetProperty("feedback", out var feedback)
                 && feedback.TryGetProperty(answer.ToString(), out var message))
        {
            details["feedback"] = message.GetString();
            if (item.Earned < item.Possible)
            {
                var fields = stage == "initial" ? Initial : Reassessment;
                var definition = fields[hazard][field];
                var choices = definition.DependsOnField is null ? definition.Options
                    : definition.OptionsByValue![draft.GetProperty(definition.DependsOnField).GetString()!];
                var scores = criterion.GetProperty("scores");
                details["best_option_ids"] = choices.Where(id => scores.GetProperty(id).GetInt32() == item.Possible);
            }
        }
        return details;
    }

    private static Dictionary<string, IReadOnlyDictionary<string, HiracAnswerField>> ReadStage(string stage) =>
        Definition.GetProperty(stage).Deserialize<Dictionary<string, Dictionary<string, HiracAnswerField>>>(Json)!
            .ToDictionary(pair => pair.Key, pair => (IReadOnlyDictionary<string, HiracAnswerField>)pair.Value);

    private static JsonElement Load()
    {
        using var stream = typeof(HotWorkAssessment).Assembly.GetManifestResourceStream("SafetyFirst.Hirac.hot_work_v6.json")!;
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }
}
