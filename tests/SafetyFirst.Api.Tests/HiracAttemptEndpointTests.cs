using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Attempts;
using SafetyFirst.Api.Features.Content;
using Xunit;

namespace SafetyFirst.Api.Tests;

[Collection(ApiTestHost.CollectionName)]
public sealed class HiracAttemptEndpointTests
{
    [LocalPostgresFact]
    public async Task FieldPracticeReplayIsPrivateAndUngraded()
    {
        await using var host = await ApiTestHost.StartAsync(environment: "Production");
        var org = await host.AddOrganizationAsync();
        await host.AddStudentAsync(org, "Field learner");
        var draft = new
        {
            hazard_id = "equipment",
            hazard_option_id = "choice_0",
            possible_harm_option_id = "choice_0",
            existing_control_option_id = "choice_0",
            control_option_id = "choice_0",
            control_reason_id = "choice_1",
            exposed_group_ids = new[] { "choice_0" },
            likelihood_id = 2,
            severity_id = 3
        };
        var sheet = new { records = new { log = "P-17", plate = "P-19", permit = "West Gate" }, identified = new[] { "equipment" }, order = new[] { "equipment" }, drafts = new { equipment = draft } };
        var payload = new
        {
            clientAttemptId = Guid.NewGuid(),
            deviceId = Guid.NewGuid(),
            caseVersionId = "wah_site_1",
            reassessmentVersionId = "wah_change_1",
            rubricVersionId = "wah_field_1",
            mode = "practice",
            startedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            completedAt = DateTimeOffset.UtcNow,
            eventId = "equipment",
            variants = new { equipment = "equipment", edge_bay = "edge_bay", platform = "platform", objects = "objects0" },
            decisions = new { initial = "defer", reassessment = "defer" },
            worksheets = new { initial = sheet, reassessment = sheet }
        };
        const string url = "/api/attempts/hirac";
        var first = await host.Client.PostAsJsonAsync(url, payload);
        first.EnsureSuccessStatusCode();
        var confirmation = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("practice", confirmation.GetProperty("assessment").GetProperty("mode").GetString());
        Assert.False(confirmation.GetProperty("assessment").TryGetProperty("passes", out _));
        var replay = await host.Client.PostAsJsonAsync(url, payload);
        Assert.Equal(confirmation.GetProperty("attemptId").GetGuid(), (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("attemptId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, (await host.Client.PostAsJsonAsync(url, payload with { eventId = "rain" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.PostAsJsonAsync(url, payload with { eventId = "rain", clientAttemptId = Guid.NewGuid() })).StatusCode);
        await host.AddStudentAsync(org, "Second learner");
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync($"{url}/{payload.clientAttemptId}")).StatusCode);
        host.SignIn(await host.AddTeacherAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.GetAsync($"{url}/{payload.clientAttemptId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.GetAsync(url + "/rubric/work_at_height")).StatusCode);
    }

    [LocalPostgresFact]
    public async Task HeightChecklistIsAvailableForPracticeOnly()
    {
        await using var host = await ApiTestHost.StartAsync(environment: "Production");
        var org = await host.AddOrganizationAsync();
        await host.AddStudentAsync(org, "Checklist learner");
        var rubric = await host.Client.GetFromJsonAsync<JsonElement>("/api/attempts/hirac/rubric/work_at_height");
        Assert.Equal("wah_field_1", rubric.GetProperty("version").GetString());
        Assert.False(rubric.GetProperty("published").GetBoolean());
        var items = rubric.GetProperty("criteria").EnumerateArray().ToArray();
        Assert.Equal(7, items.Select(x => x.GetProperty("area").GetString()).Distinct().Count());
        Assert.Contains(items, x => x.GetProperty("essential").GetBoolean());
    }

    [LocalPostgresFact]
    public async Task RecoveryPreservesDraftAndRejectsOldDevice()
    {
        await using var host = await ApiTestHost.StartAsync();
        var org = await host.AddOrganizationAsync();
        await host.AddStudentAsync(org, "Offline learner");
        const string url = "/api/attempts/hirac/";
        var deviceId = Guid.NewGuid();
        var setup = await host.Client.PostAsJsonAsync(url + "setup", new { deviceId });
        var slot = await setup.Content.ReadFromJsonAsync<JsonElement>();
        var id = slot.GetProperty("baselineId").GetGuid();
        var body = new { deviceId, authorityRevision = 1, revision = 0, mode = "independent", checkpoint = new { clientAttemptId = id, stage = "initial" } };
        (await host.Client.PutAsJsonAsync(url + "draft", body)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await host.Client.PutAsJsonAsync(url + "draft", body)).StatusCode);
        var transfer = await host.Client.PostAsJsonAsync(url + "setup", new { deviceId = Guid.NewGuid(), recoverRevision = 1 });
        var recovered = await transfer.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(id, recovered.GetProperty("independent").GetProperty("clientAttemptId").GetGuid());
        Assert.Equal(2, recovered.GetProperty("authorityRevision").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await host.Client.PutAsJsonAsync(url + "draft", body)).StatusCode);
        Assert.Equal(0, (await host.Client.GetFromJsonAsync<JsonElement>("/api/attempts")).GetProperty("total").GetInt32());
    }

    [LocalPostgresFact]
    public async Task WorkAtHeightRequiresGuidanceAndScoresFrozenStages()
    {
        await using var host = await ApiTestHost.StartAsync();
        var org = await host.AddOrganizationAsync();
        var student = await host.AddStudentAsync(org, "Height learner");
        const string url = "/api/attempts/hirac";
        var input = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "hirac_work_at_height_proposed.json")))!;
        var setup = await host.Client.PostAsJsonAsync(url + "/setup", new { deviceId = input["deviceId"]!.ToString() });
        setup.EnsureSuccessStatusCode();
        var slot = await setup.Content.ReadFromJsonAsync<JsonElement>();
        input["clientAttemptId"] = slot.GetProperty("baselineId").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await host.Client.PostAsJsonAsync(url, input)).StatusCode);
        var guided = input.DeepClone();
        guided["clientAttemptId"] = input["prerequisiteId"]!.GetValue<string>();
        guided["prerequisiteId"] = null;
        guided["mode"] = "guided";
        guided["variantId"] = "synthetic_wah_variant_2";
        guided["eventId"] = "delivery";
        guided["worksheets"]!["initial"] = input["worksheets"]!["reassessment"]!.DeepClone();
        guided["localAssessment"] = null;
        (await host.Client.PostAsJsonAsync(url, guided)).EnsureSuccessStatusCode();
        var invalid = input.DeepClone();
        invalid["generatedHazardIds"]![0] = "unknown";
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.PostAsJsonAsync(url, invalid)).StatusCode);
        invalid = input.DeepClone();
        invalid["worksheets"]!["initial"]!["drafts"]!["equipment"]!["control_option_id"] = "unknown";
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.PostAsJsonAsync(url, invalid)).StatusCode);
        var wrongOwner = await host.AddStudentAsync(org, "Other device");
        var other = await host.Client.PostAsJsonAsync(url + "/setup", new { deviceId = input["deviceId"]!.ToString() });
        var foreign = input.DeepClone();
        foreign["clientAttemptId"] = (await other.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("baselineId").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await host.Client.PostAsJsonAsync(url, foreign)).StatusCode);
        host.SignIn(student);
        input["localAssessment"]!["passes"] = true;
        // Deliberately reject the final write in the isolated test database.
        await using (var scope = host.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
            await db.Database.ExecuteSqlRawAsync("""
                ALTER TABLE assessment_results ADD CONSTRAINT fixture_abort_height
                CHECK (scorer_version <> 'provisional_wah_1') NOT VALID
                """);
            try
            {
                try
                {
                    var rejected = await host.Client.PostAsJsonAsync(url, input);
                    Assert.Equal(HttpStatusCode.InternalServerError, rejected.StatusCode);
                }
                catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { ConstraintName: "fixture_abort_height" })
                {
                    // TestServer can propagate an unhandled exception instead of returning HTTP 500.
                }
                var baseline = slot.GetProperty("baselineId").GetGuid();
                Assert.False(await db.Set<Attempt>().AnyAsync(a => a.ClientAttemptId == baseline));
                Assert.Null((await db.Set<PracticeSlot>().SingleAsync(s => s.BaselineId == baseline)).LastIndependentId);
            }
            finally
            {
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE assessment_results DROP CONSTRAINT fixture_abort_height");
            }
        }
        var replies = await Task.WhenAll(host.Client.PostAsJsonAsync(url, input), host.Client.PostAsJsonAsync(url, input));
        foreach (var reply in replies)
            reply.EnsureSuccessStatusCode();
        var confirmed = (await replies[0].Content.ReadFromJsonAsync<HiracAttemptConfirmation>())!;
        Assert.Equal(confirmed.AttemptId, (await replies[1].Content.ReadFromJsonAsync<HiracAttemptConfirmation>())!.AttemptId);
        Assert.False(confirmed.Assessment.GetProperty("passes").GetBoolean());
        Assert.Equal(25m / 7, confirmed.Assessment.GetProperty("overall_rating").GetDecimal());
        var history = await host.Client.GetFromJsonAsync<JsonElement>("/api/attempts?limit=1&offset=1");
        var progress = Assert.Single(history.GetProperty("progress").EnumerateArray());
        Assert.Equal(1, progress.GetProperty("guidedCount").GetInt32());
        Assert.Equal(confirmed.AttemptId, progress.GetProperty("baseline").GetProperty("attemptId").GetGuid());
        Assert.Equal("retry", progress.GetProperty("best").GetProperty("passOrRetry").GetString());
        input["eventId"] = "delivery";
        Assert.Equal(HttpStatusCode.Conflict, (await host.Client.PostAsJsonAsync(url, input)).StatusCode);
        host.SignIn(wrongOwner);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync(url + "/" + confirmed.ClientAttemptId)).StatusCode);
        host.SignIn(student);
        (await host.Client.GetAsync("/api/attempts/" + confirmed.AttemptId)).EnsureSuccessStatusCode();
    }

    [LocalPostgresFact]
    public async Task PersistsOneOwnerScopedAssessmentAndLinksCorrectiveRetry()
    {
        await using var host = await ApiTestHost.StartAsync();
        var school = await host.AddOrganizationAsync();
        var student = await host.AddStudentAsync(school, "HIRAC learner");
        await PublishCaseAsync(host, "unrelated_module");
        using var worksheets = JsonDocument.Parse("""
            {"initial":{"identified":["hot_work_trailing_cable"],"order":["hot_work_trailing_cable"],"drafts":{
              "hot_work_trailing_cable":{"hazard_option_id":"cable_crossing","possible_harm_option_id":"trip_fall",
                "existing_control_option_id":"floor_markings","control_option_id":"reroute_cable",
                "control_reason_id":"route","exposed_group_ids":["carriers","walkers"],"likelihood_id":3,"severity_id":3}
            }},"reassessment":{"identified":[],"order":[],"drafts":{}}}
            """);
        var now = DateTimeOffset.UtcNow;
        var input = new HiracAttemptUpload(Guid.NewGuid(), Guid.NewGuid(), null,
            "hot_work_v6", "hot_work_reassessment_v4", "hot_work_rubric_v1", now.AddMinutes(-5), now,
            worksheets.RootElement);
        const string url = "/api/attempts/hirac";
        var validJson = worksheets.RootElement.GetRawText();
        var emptyStage = "\"reassessment\":{\"identified\":[],\"order\":[],\"drafts\":{}}";
        var malformedWorksheets = new[]
        {
            validJson.Insert(1, "\"extra\":\"\\u0000\","),
            validJson.Insert(1, emptyStage + ","),
            validJson.Replace("\"initial\":{", "\"initial\":{\"extra\":\"\\u0000\","),
            validJson.Replace("\"initial\":{", "\"initial\":{\"order\":[],"),
            validJson.Replace(emptyStage, "\"reassessment\":{\"extra\":true,\"identified\":[],\"order\":[],\"drafts\":{}}"),
            validJson.Replace(emptyStage, "\"reassessment\":{\"identified\":[],\"identified\":[],\"order\":[],\"drafts\":{}}")
        };
        foreach (var malformed in malformedWorksheets)
        {
            using var document = JsonDocument.Parse(malformed);
            var rejectedId = Guid.NewGuid();
            var rejected = await host.Client.PostAsJsonAsync(url, input with { ClientAttemptId = rejectedId, Worksheets = document.RootElement });
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            await using var scope = host.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
            Assert.False(await db.Set<Attempt>().AnyAsync(a => a.ClientAttemptId == rejectedId));
        }
        var results = await Task.WhenAll(host.Client.PostAsJsonAsync(url, input), host.Client.PostAsJsonAsync(url, input));
        Assert.All(results, result => Assert.Equal(HttpStatusCode.OK, result.StatusCode));
        var confirmation = (await results[0].Content.ReadFromJsonAsync<HiracAttemptConfirmation>())!;
        var replay = (await results[1].Content.ReadFromJsonAsync<HiracAttemptConfirmation>())!;
        Assert.Equal(confirmation.AttemptId, replay.AttemptId);
        Assert.Equal(9, confirmation.Assessment.GetProperty("area_counts").GetProperty("reassessment").GetInt32());
        Assert.Equal(0m, confirmation.Assessment.GetProperty("area_points").GetProperty("reassessment").GetDecimal());
        Assert.Contains("reassessment", confirmation.Assessment.GetProperty("unmet_conditions").GetProperty("areas")
            .EnumerateArray().Select(area => area.GetString()));
        Assert.Equal(1, confirmation.Assessment.GetProperty("area_ratings").GetProperty("reassessment").GetInt32());
        Assert.DoesNotContain(
            confirmation.Assessment.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("stage").GetString() == "reassessment" && item.TryGetProperty("hazard", out _));
        Assert.Equal(HttpStatusCode.Conflict,
            (await host.Client.PostAsJsonAsync(url, input with { DeviceId = Guid.NewGuid() })).StatusCode);
        await using (var scope = host.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
            Assert.Equal(await db.Set<LearningModule>().Where(m => m.Code == "hot_work").Select(m => m.Id).SingleAsync(),
                await db.Set<ScenarioVersion>().Where(s => s.Id == db.Set<Attempt>().Where(a => a.Id == confirmation.AttemptId).Select(a => a.ScenarioVersionId).Single()).Select(s => s.ModuleId).SingleAsync());
            var scenario = await db.Set<ScenarioVersion>().SingleAsync(s => s.ModuleId == db.Set<LearningModule>().Where(m => m.Code == "hot_work").Select(m => m.Id).Single());
            scenario.Status = "draft";
            await db.SaveChangesAsync();
            var unavailable = await host.Client.PostAsJsonAsync(url, input with { ClientAttemptId = Guid.NewGuid() });
            Assert.Equal(HttpStatusCode.Conflict, unavailable.StatusCode);
            Assert.Contains("hirac_version_unavailable", await unavailable.Content.ReadAsStringAsync());
            scenario.Status = "published";
            await db.SaveChangesAsync();
        }
        var retry = input with { ClientAttemptId = Guid.NewGuid(), RetryOfClientAttemptId = input.ClientAttemptId };
        Assert.Equal(HttpStatusCode.OK, (await host.Client.PostAsJsonAsync(url, retry)).StatusCode);
        var secondRetry = retry with { ClientAttemptId = Guid.NewGuid(), RetryOfClientAttemptId = retry.ClientAttemptId };
        Assert.Equal(HttpStatusCode.OK, (await host.Client.PostAsJsonAsync(url, secondRetry)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.PostAsJsonAsync(url, secondRetry)).StatusCode);
        await using (var scope = host.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
            var corrections = await db.Set<Attempt>().Where(a => a.RetryOfId == confirmation.AttemptId)
                .Select(a => a.ClientAttemptId).ToArrayAsync();
            Assert.Contains(retry.ClientAttemptId, corrections);
            Assert.Contains(secondRetry.ClientAttemptId, corrections);
            var firstCorrection = await db.Set<Attempt>().SingleAsync(a => a.ClientAttemptId == retry.ClientAttemptId);
            var secondCorrection = await db.Set<Attempt>().SingleAsync(a => a.ClientAttemptId == secondRetry.ClientAttemptId);
            secondCorrection.RetryOfId = firstCorrection.Id;
            await db.SaveChangesAsync();
        }
        var thirdRetry = retry with { ClientAttemptId = Guid.NewGuid(), RetryOfClientAttemptId = secondRetry.ClientAttemptId };
        Assert.Equal(HttpStatusCode.OK, (await host.Client.PostAsJsonAsync(url, thirdRetry)).StatusCode);
        await using (var scope = host.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
            Assert.Equal(confirmation.AttemptId, (await db.Set<Attempt>().SingleAsync(a => a.ClientAttemptId == thirdRetry.ClientAttemptId)).RetryOfId);
        }

        await host.AddStudentAsync(school, "Different learner");
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync($"{url}/{input.ClientAttemptId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await host.Client.PostAsJsonAsync(url, retry)).StatusCode);
        host.SignIn(student);
        var saved = await host.Client.GetFromJsonAsync<HiracAttemptConfirmation>($"{url}/{input.ClientAttemptId}");
        Assert.Equal(confirmation.AttemptId, saved!.AttemptId);
    }

    [LocalPostgresFact]
    public async Task HistoryIsPrivateAndOrderedByCompletionAsync()
    {
        await using var host = await ApiTestHost.StartAsync();
        const string path = "/api/attempts";
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync(path)).StatusCode);
        var school = await host.AddOrganizationAsync();
        await host.AddStudentAsync(school, "History A");
        var empty = await host.Client.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(0, empty.GetProperty("total").GetInt32());
        Assert.Equal(10, empty.GetProperty("limit").GetInt32());
        foreach (var query in new[] { "offset=-1", "limit=0", "limit=51", "limit=two", "offset=2147483648" })
            Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.GetAsync($"{path}?{query}")).StatusCode);

        var input = CreateUpload();
        async Task<HiracAttemptConfirmation> SendAsync(HiracAttemptUpload upload)
        {
            var response = await host.Client.PostAsJsonAsync($"{path}/hirac", upload);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<HiracAttemptConfirmation>())!;
        }

        var original = await SendAsync(input);
        var retry = await SendAsync(input with { ClientAttemptId = Guid.NewGuid(), RetryOfClientAttemptId = input.ClientAttemptId, CompletedAt = input.CompletedAt.AddMinutes(1) });
        await SendAsync(input with { ClientAttemptId = Guid.NewGuid(), StartedAt = input.StartedAt.AddDays(-1), CompletedAt = input.CompletedAt.AddDays(-1) });
        var page = await host.Client.GetFromJsonAsync<JsonElement>($"{path}?limit=1");
        Assert.Equal(3, page.GetProperty("total").GetInt32());
        var row = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(retry.AttemptId, row.GetProperty("attemptId").GetGuid());
        Assert.Equal(original.AttemptId, row.GetProperty("retryOfId").GetGuid());
        Assert.Equal("corrective_retry", row.GetProperty("kind").GetString());
        Assert.Equal(13, row.EnumerateObject().Count());
        var url = $"{path}/{retry.AttemptId}";
        var detail = await host.Client.GetFromJsonAsync<JsonElement>(url);
        Assert.True(JsonElement.DeepEquals(input.Worksheets, detail.GetProperty("worksheets")));
        Assert.True(JsonElement.DeepEquals(retry.Assessment, detail.GetProperty("assessment")));
        await host.AddStudentAsync(school, "History B");
        Assert.Equal(0, (await host.Client.GetFromJsonAsync<JsonElement>(path)).GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync($"{path}/{Guid.NewGuid()}")).StatusCode);
        host.SignIn(await host.AddTeacherAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.GetAsync(url)).StatusCode);
        await host.AddManagerAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.GetAsync(url)).StatusCode);
    }

    [LocalPostgresFact]
    public async Task ConcurrentPayloadConflictLeavesOneCompleteAttemptAsync()
    {
        await using var host = await ApiTestHost.StartAsync();
        await host.AddStudentAsync(await host.AddOrganizationAsync(), "Synthetic race");
        var input = CreateUpload();
        const string path = "/api/attempts/hirac";
        var responses = await Task.WhenAll(host.Client.PostAsJsonAsync(path, input),
            host.Client.PostAsJsonAsync(path, input with { DeviceId = Guid.NewGuid() }));
        var conflict = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("attempt_payload_conflict", (await conflict.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var winner = Assert.Single(responses, r => r.IsSuccessStatusCode);
        var confirmed = (await winner.Content.ReadFromJsonAsync<HiracAttemptConfirmation>())!;
        await using var scope = host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
        Assert.Equal(1, await db.Set<Attempt>().CountAsync(a => a.ClientAttemptId == input.ClientAttemptId));
        Assert.Equal(1, await db.Set<AttemptEvent>().CountAsync(e => e.AttemptId == confirmed.AttemptId));
        Assert.Equal(1, await db.Set<AssessmentResult>().CountAsync(r => r.AttemptId == confirmed.AttemptId));
    }

    [LocalPostgresFact]
    public async Task DocumentsAttemptRoutesAsync()
    {
        await using var host = await ApiTestHost.StartAsync(environment: "Development");
        var document = await host.Client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        var paths = document.GetProperty("paths");
        foreach (var (path, method, errors) in new[]
        {
            ("/api/attempts", "get", new[] { "400" }),
            ("/api/attempts/{attemptId}", "get", new[] { "404", "500" }),
            ("/api/attempts/hirac", "post", new[] { "400", "409" }),
            ("/api/attempts/hirac/{clientAttemptId}", "get", new[] { "404" })
        })
        {
            var responses = paths.GetProperty(path).GetProperty(method).GetProperty("responses");
            foreach (var code in errors.Concat(["200", "401", "403"]))
                Assert.True(responses.TryGetProperty(code, out _), $"{path} missing {code}");
        }
    }

    [LocalPostgresFact]
    public async Task TiedCompletionTimesUseStableServerIdsAndKeepIndependentChecksDistinctAsync()
    {
        await using var host = await ApiTestHost.StartAsync();
        await host.AddStudentAsync(await host.AddOrganizationAsync(), "Synthetic tie");
        var input = CreateUpload();
        var ids = new List<Guid>();
        for (var i = 0; i < 2; i++)
        {
            var response = await host.Client.PostAsJsonAsync("/api/attempts/hirac",
                input with { ClientAttemptId = Guid.NewGuid() });
            response.EnsureSuccessStatusCode();
            ids.Add((await response.Content.ReadFromJsonAsync<HiracAttemptConfirmation>())!.AttemptId);
        }

        // Model a separate producer in this fixture. HIRAC upload cannot create independent checks.
        await using var scope = host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
        var independent = await db.Set<Attempt>().SingleAsync(a => a.Id == ids[0]);
        independent.Kind = "independent_check";
        await db.SaveChangesAsync();

        foreach (var (offset, expected) in ids.OrderDescending().Index())
        {
            var page = await host.Client.GetFromJsonAsync<JsonElement>($"/api/attempts?limit=1&offset={offset}");
            var row = Assert.Single(page.GetProperty("items").EnumerateArray());
            Assert.Equal(expected, row.GetProperty("attemptId").GetGuid());
            Assert.Equal(expected == independent.Id ? "independent_check" : "initial", row.GetProperty("kind").GetString());
            Assert.Equal(JsonValueKind.Null, row.GetProperty("retryOfId").ValueKind);
        }
    }

    private static HiracAttemptUpload CreateUpload()
    {
        using var worksheets = JsonDocument.Parse("""
            {"initial":{"identified":["hot_work_trailing_cable"],"order":["hot_work_trailing_cable"],"drafts":{
              "hot_work_trailing_cable":{"hazard_option_id":"cable_crossing","possible_harm_option_id":"trip_fall",
                "existing_control_option_id":"floor_markings","control_option_id":"reroute_cable",
                "control_reason_id":"route","exposed_group_ids":["carriers","walkers"],"likelihood_id":3,"severity_id":3}
            }},"reassessment":{"identified":[],"order":[],"drafts":{}}}
            """);
        var now = DateTimeOffset.UtcNow;
        return new HiracAttemptUpload(Guid.NewGuid(), Guid.NewGuid(), null,
            "hot_work_v6", "hot_work_reassessment_v4", "hot_work_rubric_v1", now.AddMinutes(-5), now,
            worksheets.RootElement.Clone());
    }
    private static async Task PublishCaseAsync(ApiTestHost host, string moduleCode = "hot_work")
    {
        await using var scope = host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
        if (await db.Set<ScenarioVersion>().AnyAsync(s =>
            s.VariantCode == "hot_work" && s.VersionNo == 6 &&
            db.Set<LearningModule>().Any(m => m.Id == s.ModuleId && m.Code == moduleCode)))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var rubric = new RubricVersion
        {
            Id = Guid.NewGuid(),
            VersionLabel = "hot_work_rubric_v1",
            PublishedAt = now,
            PassingRules = JsonSerializer.SerializeToElement(new { }),
            ReviewRecord = JsonSerializer.SerializeToElement(new { })
        };
        var module = new LearningModule { Id = Guid.NewGuid(), Code = moduleCode, Title = "Hot work", Kind = "tutorial" };
        db.AddRange(rubric, module, new ScenarioVersion
        {
            Id = Guid.NewGuid(),
            ModuleId = module.Id,
            RubricVersionId = rubric.Id,
            VariantCode = "hot_work",
            VersionNo = 6,
            PackageUrl = "https://example.test/" + moduleCode + ".json",
            PackageSha256 = new string('0', 64),
            Status = "published",
            ReviewedAt = now
        });
        await db.SaveChangesAsync();
    }
}
