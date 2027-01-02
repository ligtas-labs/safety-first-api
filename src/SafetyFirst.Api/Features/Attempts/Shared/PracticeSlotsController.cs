using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Content;

namespace SafetyFirst.Api.Features.Attempts;

public sealed record SetupRequest(Guid DeviceId, int? RecoverRevision = null);
public sealed record DraftRequest(Guid DeviceId, int AuthorityRevision, int Revision, string Mode, JsonElement Checkpoint);

[Authorize, ApiController, Route(AttemptHistory.Prefix + "/hirac")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PracticeSlotsController(SafetyFirstDbContext db, IWebHostEnvironment environment) : ControllerBase
{
    private const string Module = "work_at_height";

    [HttpGet("rubric/work_at_height")]
    public async Task<IActionResult> Checklist(CancellationToken ct)
    {
        if (await AttemptHistory.GetLearnerIdAsync(db, User, ct) == null) return Forbid();
        var rubric = await db.Set<RubricVersion>().AsNoTracking().SingleOrDefaultAsync(r =>
            r.Id == Guid.Parse("6c2f422c-9c61-436e-b389-2bbc5c732570") && r.VersionLabel == "wah_field_1" && r.PublishedAt == null, ct);
        if (rubric == null) return NotFound();
        var criteria = await db.Set<RubricCriterion>().Where(c => c.RubricVersionId == rubric.Id)
            .OrderBy(c => c.AreaCode).ThenBy(c => c.RequirementCode)
            .Select(c => new { area = c.AreaCode, code = c.RequirementCode, c.Essential, c.EvaluationConfig, c.Explanation })
            .ToListAsync(ct);
        return Ok(new { version = rubric.VersionLabel, published = false, rubric.PassingRules, criteria });
    }

    [HttpPost("setup")]
    public async Task<IActionResult> Setup(SetupRequest request, CancellationToken ct)
    {
        if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing")) return NotFound();
        if (await AttemptHistory.GetLearnerIdAsync(db, User, ct) is not { } learner) return Forbid();
        if (request.DeviceId == Guid.Empty) return BadRequest();
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO practice_slots ("LearnerId","ModuleCode","DeviceId","BaselineId","AuthorityRevision","Revision")
            VALUES ({learner},{Module},{request.DeviceId},{id},1,0) ON CONFLICT DO NOTHING
            """, ct);
        var slot = await db.Set<PracticeSlot>().SingleAsync(s => s.LearnerId == learner && s.ModuleCode == Module, ct);
        if (slot.DeviceId != request.DeviceId)
        {
            if (request.RecoverRevision != slot.Revision)
                return Conflict(new { code = "device_transfer_required", slot.Revision });
            slot.DeviceId = request.DeviceId;
            slot.AuthorityRevision++;
            slot.Revision++;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return Conflict(new { code = "revision_conflict" }); }
        }
        return Ok(new
        {
            slot.BaselineId,
            slot.AuthorityRevision,
            slot.Revision,
            slot.LastIndependentId,
            guided = Parse(slot.GuidedDraft),
            independent = Parse(slot.IndependentDraft)
        });
    }

    private static JsonElement? Parse(string? value) => value == null ? null : JsonSerializer.Deserialize<JsonElement>(value);

    [HttpPut("draft"), RequestSizeLimit(65536)]
    public async Task<IActionResult> SaveDraft(DraftRequest request, CancellationToken ct)
    {
        if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing")) return NotFound();
        if (await AttemptHistory.GetLearnerIdAsync(db, User, ct) is not { } learner) return Forbid();
        var slot = await db.Set<PracticeSlot>().SingleOrDefaultAsync(s => s.LearnerId == learner && s.ModuleCode == Module, ct);
        if (slot == null || slot.DeviceId != request.DeviceId || slot.AuthorityRevision != request.AuthorityRevision)
            return Conflict(new { code = "authority_revoked" });
        if (slot.Revision != request.Revision) return Conflict(new { code = "revision_conflict" });
        if (request.Mode is not ("guided" or "independent") || request.Checkpoint.ValueKind != JsonValueKind.Object
            || !request.Checkpoint.TryGetProperty("clientAttemptId", out var key) || key.ValueKind != JsonValueKind.String
            || !key.TryGetGuid(out var id) || id == Guid.Empty) return BadRequest();
        if (await db.Set<Attempt>().AnyAsync(a => a.LearnerId == learner && a.ClientAttemptId == id, ct)
            || (request.Mode == "independent" && slot.LastIndependentId == null && slot.BaselineId != id)
            || (request.Mode == "guided" && slot.BaselineId == id)) return Conflict(new { code = "attempt_locked" });
        var previous = Parse(request.Mode == "guided" ? slot.GuidedDraft : slot.IndependentDraft);
        if (previous is { } draft && draft.GetProperty("clientAttemptId").GetGuid() != id)
            return Conflict(new { code = "attempt_locked" });
        if (request.Mode == "guided") slot.GuidedDraft = request.Checkpoint.GetRawText();
        else slot.IndependentDraft = request.Checkpoint.GetRawText();
        slot.Revision++;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(new { code = "revision_conflict" }); }
        return Ok(new { slot.Revision });
    }
}
