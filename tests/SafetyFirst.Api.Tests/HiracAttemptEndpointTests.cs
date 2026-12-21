using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Attempts;
using Xunit;

namespace SafetyFirst.Api.Tests;

[Collection(ApiTestHost.CollectionName)]
public sealed class HiracAttemptEndpointTests
{
    [LocalPostgresFact]
    public async Task PersistsOneOwnerScopedAssessmentAndLinksCorrectiveRetry()
    {
        await using var host = await ApiTestHost.StartAsync();
        var school = await host.AddOrganizationAsync();
        var student = await host.AddStudentAsync(school, "HIRAC learner");
        var input = CreateUpload();
        const string url = "/api/attempts/hirac";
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
        var retry = input with { ClientAttemptId = Guid.NewGuid(), RetryOfClientAttemptId = input.ClientAttemptId };
        Assert.Equal(HttpStatusCode.OK, (await host.Client.PostAsJsonAsync(url, retry)).StatusCode);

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
}
