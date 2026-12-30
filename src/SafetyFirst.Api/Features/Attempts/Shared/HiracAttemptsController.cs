using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Content;

namespace SafetyFirst.Api.Features.Attempts;

public sealed record HiracAttemptUpload(
    Guid ClientAttemptId, Guid DeviceId, Guid? RetryOfClientAttemptId,
    string CaseVersionId, string ReassessmentVersionId, string RubricVersionId,
    DateTimeOffset StartedAt, DateTimeOffset CompletedAt, JsonElement Worksheets)
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, JsonElement>? Evidence { get; init; }
}

public sealed record HiracAttemptConfirmation(Guid AttemptId, Guid ClientAttemptId, JsonElement Assessment);

[Authorize, ApiController, Route(AttemptHistory.Prefix + "/hirac")]
public sealed partial class HiracAttemptsController(SafetyFirstDbContext db, IWebHostEnvironment environment) : ControllerBase
{
    private const string SnapshotType = AttemptHistory.Snapshot;
    private const string ScorerVersion = "hirac_v1";

    [HttpPost]
    [ProducesResponseType<HiracAttemptConfirmation>(200)]
    [ProducesResponseType<AttemptError>(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType<AttemptError>(409)]
    [ProducesResponseType(413)]
    [RequestSizeLimit(65_536)]
    public async Task<IActionResult> UploadAsync(HiracAttemptUpload input, CancellationToken ct)
    {
        if (await AttemptHistory.GetLearnerIdAsync(db, User, ct) is not { } learner)
            return Forbid();
        if (input.ClientAttemptId == Guid.Empty || input.DeviceId == Guid.Empty
            || input.StartedAt == default || input.CompletedAt < input.StartedAt
            || input.RetryOfClientAttemptId == input.ClientAttemptId
            || input.Worksheets.ValueKind != JsonValueKind.Object)
            return BadRequest(new { code = "invalid_attempt_metadata" });

        var hash = Hash(input);
        var existing = await FindAttemptAsync(learner, input.ClientAttemptId, ct);
        if (existing is not null)
            return existing.PayloadHash == hash ? await ConfirmationAsync(existing, ct) : Collision();

        if (input.Evidence is { Count: > 0 })
        {
            // Shared development runs the production container. The draft exists
            // only on databases explicitly opted into the field preview.
            if (input.CaseVersionId == "wah_site_1")
                return await SaveFieldPractice(input, learner, hash, ct);
            if (input.CaseVersionId != "synthetic_wah_case_1" || (!environment.IsDevelopment() && !environment.IsEnvironment("Testing")))
                return Conflict(new { code = "unsupported_hirac_version" });
            return await UploadHeight(input, learner, hash, ct);
        }

        if (input.CaseVersionId != HotWorkAssessment.CaseVersionId
            || input.ReassessmentVersionId != HotWorkAssessment.ReassessmentVersionId
            || input.RubricVersionId != HotWorkAssessment.RubricVersionId)
            return Conflict(new { code = "unsupported_hirac_version" });

        var scenarios = await (
            from scenario in db.Set<ScenarioVersion>().AsNoTracking()
            join module in db.Set<LearningModule>() on scenario.ModuleId equals module.Id
            join rubric in db.Set<RubricVersion>() on scenario.RubricVersionId equals rubric.Id
            where module.Code == HotWorkAssessment.ModuleCode && scenario.VariantCode == "hot_work" && scenario.VersionNo == 6
                && scenario.Status == "published" && rubric.PublishedAt != null
                && rubric.VersionLabel == input.RubricVersionId
            select scenario.Id).Take(2).ToArrayAsync(ct);
        if (scenarios.Length != 1)
            return Conflict(new { code = "hirac_version_unavailable" });

        Attempt? parent = null;
        if (input.RetryOfClientAttemptId is { } parentId)
        {
            parent = await FindAttemptAsync(learner, parentId, ct);
            if (parent is null || parent.ScenarioVersionId != scenarios[0])
                return Conflict(new { code = "retry_parent_unavailable" });
            var visited = new HashSet<Guid>();
            while (parent.RetryOfId is { } ancestorId)
            {
                if (!visited.Add(parent.Id))
                    return Conflict(new { code = "retry_parent_unavailable" });
                parent = await db.Set<Attempt>().AsNoTracking().SingleOrDefaultAsync(
                    attempt => attempt.Id == ancestorId && attempt.LearnerId == learner
                        && attempt.ScenarioVersionId == scenarios[0], ct);
                if (parent is null)
                    return Conflict(new { code = "retry_parent_unavailable" });
            }
        }
        if (HotWorkAssessment.Validate(input.Worksheets) is { } error)
            return BadRequest(new { code = error });

        var assessment = HotWorkAssessment.Grade(input.Worksheets);
        var now = DateTimeOffset.UtcNow;
        var attempt = new Attempt
        {
            Id = Guid.NewGuid(),
            LearnerId = learner,
            ScenarioVersionId = scenarios[0],
            RetryOfId = parent?.Id,
            Kind = parent is null ? "initial" : "corrective_retry",
            DeviceId = input.DeviceId,
            StartedAt = input.StartedAt.ToUniversalTime(),
            CompletedAt = input.CompletedAt.ToUniversalTime(),
            ReceivedAt = now,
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
            Payload = JsonSerializer.SerializeToElement(new { input.Worksheets, assessment })
        }, new AssessmentResult
        {
            Id = Guid.NewGuid(),
            AttemptId = attempt.Id,
            ScorerVersion = ScorerVersion,
            OverallRating = assessment.GetProperty("overall_rating").GetDecimal(),
            PassOrRetry = assessment.GetProperty("passes").GetBoolean() ? "pass" : "retry",
            ScoredAt = now
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            existing = await FindAttemptAsync(learner, input.ClientAttemptId, ct);
            if (existing is null)
                throw;
            return existing.PayloadHash == hash ? await ConfirmationAsync(existing, ct) : Collision();
        }
        return Ok(new HiracAttemptConfirmation(attempt.Id, attempt.ClientAttemptId, assessment));
    }

    [HttpGet("{clientAttemptId:guid}")]
    [ProducesResponseType<HiracAttemptConfirmation>(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetAsync(Guid clientAttemptId, CancellationToken ct)
    {
        if (await AttemptHistory.GetLearnerIdAsync(db, User, ct) is not { } learner)
            return Forbid();
        var attempt = await FindAttemptAsync(learner, clientAttemptId, ct);
        return attempt is null ? NotFound() : await ConfirmationAsync(attempt, ct);
    }

    private Task<Attempt?> FindAttemptAsync(Guid learner, Guid clientAttemptId, CancellationToken ct) =>
        db.Set<Attempt>().AsNoTracking().SingleOrDefaultAsync(
            attempt => attempt.LearnerId == learner && attempt.ClientAttemptId == clientAttemptId, ct);

    private async Task<IActionResult> ConfirmationAsync(Attempt attempt, CancellationToken ct)
    {
        var snapshot = await db.Set<AttemptEvent>().AsNoTracking().SingleOrDefaultAsync(
            item => item.AttemptId == attempt.Id && item.EventType == SnapshotType, ct);
        return snapshot is null
            ? NotFound()
            : Ok(new HiracAttemptConfirmation(attempt.Id, attempt.ClientAttemptId, snapshot.Payload.GetProperty("assessment")));
    }

    private IActionResult Collision() => Conflict(new { code = "attempt_payload_conflict" });

    private static string Hash(HiracAttemptUpload upload)
    {
        var payload = JsonSerializer.SerializeToElement(upload with
        {
            StartedAt = upload.StartedAt.ToUniversalTime(),
            CompletedAt = upload.CompletedAt.ToUniversalTime()
        });
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
            WriteCanonical(writer, payload);
        return Convert.ToHexStringLower(SHA256.HashData(buffer.ToArray()));
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in value.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray())
                    WriteCanonical(writer, item);
                writer.WriteEndArray();
                break;
            default:
                value.WriteTo(writer);
                break;
        }
    }
}
