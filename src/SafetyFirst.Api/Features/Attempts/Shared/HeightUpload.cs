using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Features.Content;
using System.Text.Json;

namespace SafetyFirst.Api.Features.Attempts;

public sealed partial class HiracAttemptsController
{
    private static bool ValidObject(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String) return !value.GetString()!.Contains('\0');
        if (value.ValueKind == JsonValueKind.Array) return value.EnumerateArray().All(ValidObject);
        if (value.ValueKind != JsonValueKind.Object) return true;
        var names = new HashSet<string>(StringComparer.Ordinal);
        return value.EnumerateObject().All(p => !p.Name.Contains('\0') && names.Add(p.Name) && ValidObject(p.Value));
    }

    private async Task<IActionResult> UploadHeight(HiracAttemptUpload input, Guid learner, string hash, CancellationToken ct)
    {
        if (input.RubricVersionId != "provisional_wah_1" || input.ReassessmentVersionId != "synthetic_wah_event_1")
            return Conflict(new { code = "unsupported_hirac_version" });
        var scenario = await (from s in db.Set<ScenarioVersion>()
                              join m in db.Set<LearningModule>() on s.ModuleId equals m.Id
                              join r in db.Set<RubricVersion>() on s.RubricVersionId equals r.Id
                              where m.Code == "work_at_height" && s.VariantCode == input.CaseVersionId && s.VersionNo == 1
                                  && s.Status == "published" && r.PublishedAt != null && r.VersionLabel == input.RubricVersionId
                              select s.Id).SingleOrDefaultAsync(ct);
        if (scenario == Guid.Empty) return Conflict(new { code = "hirac_version_unavailable" });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var slot = await db.Set<PracticeSlot>().FromSqlInterpolated($"""
            SELECT * FROM practice_slots WHERE "LearnerId" = {learner} AND "ModuleCode" = 'work_at_height' FOR UPDATE
            """).SingleOrDefaultAsync(ct);
        var existing = await FindAttemptAsync(learner, input.ClientAttemptId, ct);
        if (existing != null) return existing.PayloadHash == hash ? await ConfirmationAsync(existing, ct) : Collision();
        if (slot == null) return Conflict(new { code = "setup_required" });
        var evidence = JsonSerializer.SerializeToElement(input.Evidence);
        bool guided;
        Attempt? previous = null;
        JsonElement assessment;
        try
        {
            if (!ValidObject(evidence) || !ValidObject(input.Worksheets)) throw new InvalidDataException();
            var mode = evidence.GetProperty("mode").GetString();
            if (mode is not ("guided" or "independent") || evidence.GetProperty("moduleCode").GetString() != "work_at_height"
                || evidence.GetProperty("schemaVersion").GetInt32() != 2 || input.RetryOfClientAttemptId.HasValue)
                throw new InvalidDataException();
            if (slot.DeviceId != input.DeviceId || slot.AuthorityRevision != evidence.GetProperty("authorityRevision").GetInt32())
                return Conflict(new { code = "authority_revoked" });
            guided = mode == "guided";
            if (guided)
            {
                if (slot.BaselineId == input.ClientAttemptId || (slot.LastIndependentId == null && evidence.GetProperty("variantId").GetString() == "synthetic_wah_variant_1"))
                    return Conflict(new { code = "reserved_baseline" });
            }
            else
            {
                var prerequisite = evidence.GetProperty("prerequisiteId").GetGuid();
                if (!await db.Set<Attempt>().AnyAsync(a => a.LearnerId == learner && a.ClientAttemptId == prerequisite
                    && a.ScenarioVersionId == scenario && a.Kind == "guided", ct))
                    return Conflict(new { code = "guided_completion_pending" });
                if (slot.LastIndependentId == null)
                {
                    if (slot.BaselineId != input.ClientAttemptId || evidence.GetProperty("variantId").GetString() != "synthetic_wah_variant_1"
                        || evidence.GetProperty("previousAttemptId").ValueKind != JsonValueKind.Null)
                        return Conflict(new { code = "baseline_required" });
                }
                else
                {
                    var prior = evidence.GetProperty("previousAttemptId");
                    if (prior.ValueKind != JsonValueKind.String || prior.GetGuid() != slot.LastIndependentId)
                        return Conflict(new { code = "retry_parent_unavailable" });
                    previous = await FindAttemptAsync(learner, prior.GetGuid(), ct);
                    if (previous == null || previous.ScenarioVersionId != scenario) return Conflict(new { code = "retry_parent_unavailable" });
                }
            }
            assessment = WorkAtHeightAssessment.Grade(input, evidence, guided);
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or FormatException or InvalidDataException)
        {
            return BadRequest(new { code = "invalid_height_evidence" });
        }
        var draft = guided ? slot.GuidedDraft : slot.IndependentDraft;
        if (draft != null && JsonSerializer.Deserialize<JsonElement>(draft).GetProperty("clientAttemptId").GetGuid() != input.ClientAttemptId)
            return Conflict(new { code = "attempt_locked" });
        if (guided) slot.GuidedDraft = null;
        else
        {
            slot.IndependentDraft = null;
            slot.LastIndependentId = input.ClientAttemptId;
        }
        slot.Revision++;
        var now = DateTimeOffset.UtcNow;
        var attempt = new Attempt
        {
            Id = Guid.NewGuid(),
            LearnerId = learner,
            ScenarioVersionId = scenario,
            RetryOfId = previous?.Id,
            Kind = guided ? "guided" : previous == null ? "initial" : "independent_check",
            DeviceId = input.DeviceId,
            StartedAt = input.StartedAt.ToUniversalTime(),
            CompletedAt = input.CompletedAt.ToUniversalTime(),
            ReceivedAt = now,
            ValidationStatus = "accepted",
            PayloadHash = hash,
            ClientAttemptId = input.ClientAttemptId
        };
        db.Add(attempt);
        db.Add(new AttemptEvent
        {
            Id = Guid.NewGuid(),
            AttemptId = attempt.Id,
            SequenceNo = 1,
            EventType = SnapshotType,
            Payload = JsonSerializer.SerializeToElement(new { input.Worksheets, assessment, evidence })
        });
        if (!guided) db.Add(new AssessmentResult
        {
            Id = Guid.NewGuid(),
            AttemptId = attempt.Id,
            ScorerVersion = input.RubricVersionId,
            OverallRating = assessment.GetProperty("overall_rating").GetDecimal(),
            PassOrRetry = assessment.GetProperty("passes").GetBoolean() ? "pass" : "retry",
            ScoredAt = now
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Ok(new HiracAttemptConfirmation(attempt.Id, input.ClientAttemptId, assessment));
    }
}
