using System.Text.Json;

namespace SafetyFirst.Api.Features.Attempts;

// Development-only synthetic answer set, separate from reviewed content.
internal static class WorkAtHeightAssessment
{
    private static readonly string[] Hazards = ["activity", "edge_bay", "equipment", "platform", "scaffold", "traffic"];
    private static readonly string[] ChoiceFields = ["hazard_option_id", "possible_harm_option_id", "existing_control_option_id", "control_option_id", "control_reason_id"];

    private static string[] Strings(JsonElement array) => array.EnumerateArray().Select(v => v.GetString()!).ToArray();

    internal static JsonElement Grade(HiracAttemptUpload input, JsonElement evidence, bool guided)
    {
        var variant = evidence.GetProperty("variantId").GetString();
        var eventId = evidence.GetProperty("eventId").GetString();
        if ((variant, eventId) is not (("synthetic_wah_variant_1", "equipment") or ("synthetic_wah_variant_2", "delivery"))
            || !Strings(evidence.GetProperty("generatedHazardIds")).Order().SequenceEqual(Hazards.Order()))
            throw new InvalidDataException();
        var items = new List<object>();
        var scores = new List<HiracItemScore>();
        var missed = false;
        void Check(string stage, string area, string label, bool correct, string? hazard = null, bool essential = false)
        {
            int earned = correct ? 1 : 0;
            missed |= essential && !correct;
            scores.Add(new(area, earned, 1, essential));
            items.Add(new
            {
                stage,
                area,
                label,
                earned,
                possible = 1,
                essential,
                hazard,
                feedback = correct ? "Requirement met." : $"Review {label} during {stage}."
            });
        }
        foreach (var stage in new[] { "initial", "reassessment" })
        {
            var sheet = input.Worksheets.GetProperty(stage);
            var ids = Strings(sheet.GetProperty("identified"));
            var order = Strings(sheet.GetProperty("order"));
            var drafts = sheet.GetProperty("drafts");
            if (ids.Length != ids.Distinct().Count() || ids.Except(Hazards).Any()
                || !ids.Order().SequenceEqual(order.Order())
                || !ids.Order().SequenceEqual(drafts.EnumerateObject().Select(x => x.Name).Order())
                || sheet.GetProperty("confirmedNone").GetBoolean() != (ids.Length == 0))
                throw new InvalidDataException();
            foreach (var hazard in Hazards)
            {
                bool found = drafts.TryGetProperty(hazard, out var draft);
                var answers = new Dictionary<string, bool>();
                bool risk = false, people = false;
                if (found)
                {
                    foreach (var field in ChoiceFields)
                    {
                        string? choice = draft.GetProperty(field).GetString();
                        if (choice is not ("choice_0" or "choice_1" or "choice_2")) throw new InvalidDataException();
                        answers[field] = choice == "choice_0";
                    }
                    var exposed = Strings(draft.GetProperty("exposed_group_ids"));
                    if (exposed.Length != 1 || exposed[0] is not ("choice_0" or "choice_1")) throw new InvalidDataException();
                    people = exposed[0] == "choice_0";
                    int likelihood = draft.GetProperty("likelihood_id").GetInt32();
                    int severity = draft.GetProperty("severity_id").GetInt32();
                    if (likelihood is < 1 or > 5 || severity is < 1 or > 5) throw new InvalidDataException();
                    risk = likelihood == 2 && severity == 3;
                }
                bool controls = found && answers["control_option_id"] && answers["control_reason_id"] && answers["existing_control_option_id"];
                if (stage == "initial")
                {
                    Check(stage, "hazard_identification", "Identify " + hazard, found && answers["hazard_option_id"], hazard, hazard == "edge_bay");
                    Check(stage, "hazard_identification", "People exposed", people, hazard);
                    Check(stage, "risk_assessment", "Risk rating", risk, hazard);
                    Check(stage, "protective_measures", "Controls and rationale", controls, hazard);
                    Check(stage, "protective_measures", "Possible harm", found && answers["possible_harm_option_id"], hazard);
                }
                else Check(stage, "reassessment", "Revised risk and controls", risk && controls && people && answers["hazard_option_id"] && answers["possible_harm_option_id"], hazard);
            }
            if (stage == "initial") Check(stage, "risk_assessment", "Risk priority", order.SequenceEqual(Hazards.Where(ids.Contains)));
        }
        var decisions = evidence.GetProperty("decisions");
        foreach (var stage in new[] { "initial", "reassessment" })
        {
            string? decision = decisions.GetProperty(stage).GetString();
            if (decision is not ("proceed" or "defer")) throw new InvalidDataException();
            Check(stage, "documentation", "Inspection decision", decision == (stage == "initial" ? "proceed" : "defer"));
        }
        foreach (var (group, field, key) in new[] {
            ("planning","responsibility","role"), ("planning","procedure","procedure"), ("planning","training","training"),
            ("emergency","equipment","equipment"), ("emergency","route","route"), ("emergency","assembly","assembly"),
            ("emergency","headcount","method"), ("documentation","inspectionResponse","response") })
        {
            var choice = decisions.GetProperty(group).GetProperty(field).GetString();
            if (choice != key + "_1" && choice != key + "_2") throw new InvalidDataException();
            Check("initial", group switch { "planning" => "safety_planning", "emergency" => "emergency_preparedness", _ => "documentation" }, field, choice == key + "_1");
        }
        var resources = Strings(decisions.GetProperty("planning").GetProperty("resources"));
        var records = Strings(decisions.GetProperty("documentation").GetProperty("records"));
        if (resources is not (["resource_1"] or ["resource_2"]) || records.Distinct().Count() != records.Length
            || records.Except(["record_1", "record_2", "record_3"]).Any()) throw new InvalidDataException();
        Check("initial", "safety_planning", "Resources", resources[0] == "resource_1");
        Check("initial", "documentation", "Inspection records", records.Length == 3);
        if (guided)
        {
            if (missed) throw new InvalidDataException();
            return JsonSerializer.SerializeToElement(new { status = "confirmed", mode = "guided" });
        }
        var result = HiracAreaScoring.Calculate(scores);
        return JsonSerializer.SerializeToElement(new
        {
            status = "confirmed",
            items,
            area_ratings = result.AreaRatings,
            area_points = result.AreaPoints,
            area_counts = result.AreaCounts,
            area_percentages = result.AreaPercentages,
            overall_rating = result.OverallRating,
            passes = result.Passes,
            unmet_conditions = new
            {
                overall_below_three = result.OverallRating < 3,
                essential = missed,
                areas = result.AreaRatings.Where(p => p.Value < 2).Select(p => p.Key)
            }
        }, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
    }
}
