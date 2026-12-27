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
    public async Task PersistsOneOwnerScopedAssessmentAndLinksCorrectiveRetry()
    {
        await using var host = await ApiTestHost.StartAsync();
        var school = await host.AddOrganizationAsync();
        var student = await host.AddStudentAsync(school, "HIRAC learner");
        await PublishCase(host);
        await PublishCase(host, "unrelated_module");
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

    private static async Task PublishCase(ApiTestHost host, string moduleCode = "hot_work")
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
