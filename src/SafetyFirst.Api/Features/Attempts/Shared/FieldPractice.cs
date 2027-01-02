using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Features.Content;
using System.Text.Json;

namespace SafetyFirst.Api.Features.Attempts;

public sealed partial class HiracAttemptsController
{
    // Private, ungraded field evidence cannot unlock an independent attempt.
    private async Task<IActionResult> SaveFieldPractice(HiracAttemptUpload input, Guid learner, string hash, CancellationToken ct)
    {
        if (input.RubricVersionId != "wah_field_1" || input.ReassessmentVersionId != "wah_change_1")
            return Conflict(new { code = "unsupported_hirac_version" });
        var evidence = JsonSerializer.SerializeToElement(input.Evidence);
        try
        {
            if (!ValidFieldPractice(input, evidence)) return BadRequest(new { code = "invalid_height_evidence" });
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return BadRequest(new { code = "invalid_height_evidence" });
        }
        var scenario = await (from s in db.Set<ScenarioVersion>()
                              join r in db.Set<RubricVersion>() on s.RubricVersionId equals r.Id
                              join m in db.Set<LearningModule>() on s.ModuleId equals m.Id
                              where s.Id == Guid.Parse("6c2f422c-9c61-436e-b389-2bbc5c732571")
                                && r.Id == Guid.Parse("6c2f422c-9c61-436e-b389-2bbc5c732570")
                                && m.Code == "work_at_height" && s.VariantCode == input.CaseVersionId && s.VersionNo == 1
                                && s.Status == "draft" && r.PublishedAt == null && r.VersionLabel == input.RubricVersionId
                              select s.Id).SingleOrDefaultAsync(ct);
        if (scenario == Guid.Empty) return Conflict(new { code = "hirac_version_unavailable" });
        var assessment = JsonSerializer.SerializeToElement(new { status = "confirmed", mode = "practice", version = input.RubricVersionId });
        var attempt = new Attempt
        {
            Id = Guid.NewGuid(),
            LearnerId = learner,
            ScenarioVersionId = scenario,
            Kind = "practice",
            DeviceId = input.DeviceId,
            StartedAt = input.StartedAt.ToUniversalTime(),
            CompletedAt = input.CompletedAt.ToUniversalTime(),
            ReceivedAt = DateTimeOffset.UtcNow,
            ValidationStatus = "accepted",
            PayloadHash = hash,
            ClientAttemptId = input.ClientAttemptId
        };
        db.AddRange(attempt, new AttemptEvent
        {
            Id = Guid.NewGuid(),
            AttemptId = attempt.Id,
            SequenceNo = 1,
            EventType = SnapshotType,
            Payload = JsonSerializer.SerializeToElement(new { input.Worksheets, assessment, evidence })
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            var saved = await FindAttemptAsync(learner, input.ClientAttemptId, ct);
            if (saved == null) throw;
            return saved.PayloadHash == hash ? await ConfirmationAsync(saved, ct) : Collision();
        }
        return Ok(new HiracAttemptConfirmation(attempt.Id, attempt.ClientAttemptId, assessment));
    }

    private static bool ValidFieldPractice(HiracAttemptUpload input, JsonElement evidence)
    {
        if (input.RetryOfClientAttemptId != null || !ValidObject(evidence) || !ValidObject(input.Worksheets)
            || evidence.GetProperty("mode").GetString() != "practice" || evidence.EnumerateObject().Count() != 4
            || input.Worksheets.EnumerateObject().Count() != 2) return false;
        string[] fixedIds = ["equipment", "activity", "platform", "bay_tag", "edge_bay", "deck_gap", "loose_ladder", "drop_zone", "lanyard"];
        string[] rotating = ["height", "objects", "scaffold", "fire", "electrical", "exposure", "weather", "traffic", "housekeeping", "ppe", "access"];
        var groups = new HashSet<string>();
        foreach (var pair in evidence.GetProperty("variants").EnumerateObject())
        {
            var value = pair.Value.GetString();
            if (fixedIds.Contains(pair.Name) ? value != pair.Name :
                !rotating.Contains(pair.Name) || !(value == pair.Name + "0" || value == pair.Name + "1" || value == pair.Name + "2")) return false;
            groups.Add(pair.Name);
        }
        if (groups.Count is < 4 or > 8 || !groups.Overlaps(["edge_bay", "deck_gap"])
            || !groups.Overlaps(["platform", "height", "lanyard", "scaffold"])
            || !groups.Overlaps(["equipment", "bay_tag", "loose_ladder", "access"])
            || !groups.Overlaps(["activity", "objects", "drop_zone"])) return false;
        string[] targets = evidence.GetProperty("eventId").GetString() switch
        {
            "equipment" when groups.Contains("equipment") => ["equipment"],
            "delivery" when groups.Contains("access") => ["access"],
            "activity" when groups.Contains("activity") => ["activity"],
            "rain" => ["slippery_floor", "wet_wiring"],
            "earthquake" => ["quake_debris"],
            "fire" => ["event_fire"],
            _ => []
        };
        if (targets.Length == 0 || evidence.GetProperty("decisions").EnumerateObject().Count() != 2) return false;
        foreach (var stage in new[] { "initial", "reassessment" })
        {
            if (evidence.GetProperty("decisions").GetProperty(stage).GetString() is not ("defer" or "proceed")) return false;
            var sheet = input.Worksheets.GetProperty(stage);
            var ids = sheet.GetProperty("identified").EnumerateArray().Select(x => x.GetString()!).ToArray();
            var order = sheet.GetProperty("order").EnumerateArray().Select(x => x.GetString()!).ToArray();
            var drafts = sheet.GetProperty("drafts");
            if (sheet.TryGetProperty("records", out var records))
            {
                if (records.EnumerateObject().Count() != 3
                    || records.GetProperty("log").GetString() is not ("P-17" or "P-19")
                    || records.GetProperty("plate").GetString() is not ("P-19" or "P-22")
                    || records.GetProperty("permit").GetString() is not ("East Gate" or "West Gate")) return false;
            }
            if (sheet.EnumerateObject().Count() != (records.ValueKind == JsonValueKind.Undefined ? 3 : 4) || ids.Length == 0 || ids.Length != ids.Distinct().Count() || ids.Length != order.Length || !ids.ToHashSet().SetEquals(order)
                || ids.Length != drafts.EnumerateObject().Count() || ids.Any(string.IsNullOrWhiteSpace)
                || (stage == "initial" ? !groups.IsSupersetOf(ids) : !ids.ToHashSet().SetEquals(targets))) return false;
            foreach (var id in ids)
            {
                var row = drafts.GetProperty(id);
                if (row.EnumerateObject().Count() != 9 || row.GetProperty("hazard_id").GetString() != id || row.GetProperty("likelihood_id").GetInt32() is < 1 or > 5
                    || row.GetProperty("severity_id").GetInt32() is < 1 or > 5) return false;
                foreach (var key in new[] { "hazard_option_id", "possible_harm_option_id", "existing_control_option_id", "control_option_id", "control_reason_id" })
                    if (!Choice(row.GetProperty(key))) return false;
                var people = row.GetProperty("exposed_group_ids");
                if (people.GetArrayLength() is < 1 or > 3 || !people.EnumerateArray().All(Choice)
                    || people.EnumerateArray().Select(x => x.GetString()).Distinct().Count() != people.GetArrayLength()) return false;
            }
        }
        return true;
    }

    private static bool Choice(JsonElement value) => value.GetString() is "choice_0" or "choice_1" or "choice_2";
}
