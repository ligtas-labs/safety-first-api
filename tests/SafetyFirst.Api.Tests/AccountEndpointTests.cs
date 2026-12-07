using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
using System.Net.Http.Headers;

namespace SafetyFirst.Api.Tests;

[Collection(ApiTestHost.CollectionName)]
public sealed class AccountEndpointTests
{
    [LocalPostgresFact]
    public async Task Verified_student_provisions_once_and_can_update_only_their_display_name()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var client = fixture.Client;
        var organizationId = await fixture.AddOrganizationAsync();
        var subject = fixture.Subject;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/account")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PatchAsJsonAsync("/api/account", new { displayName = "Anonymous" })).StatusCode);
        foreach (var invalid in new[] { "malformed", fixture.Token(subject, true, tokenIssuer: "https://other-auth.example.test"),
            fixture.Token(subject, true, expiry: DateTime.UtcNow.AddMinutes(-1)) })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", invalid);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/account")).StatusCode);
        }
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fixture.Token(subject, true, "wrong"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/account")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fixture.Token(subject, false));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/account")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fixture.Token(subject, true));
        var unprovisioned = await client.GetFromJsonAsync<JsonElement>("/api/account");
        Assert.Equal("needsOnboarding", unprovisioned.GetProperty("status").GetString());
        Assert.False(unprovisioned.TryGetProperty("id", out _));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/account/student",
            new { organizationId = organizationId, displayName = "Learner", role = "teacher" })).StatusCode);
        var body = new { organizationId = organizationId, displayName = "Learner" };
        var attempts = await Task.WhenAll(client.PostAsJsonAsync("/api/account/student", body),
            client.PostAsJsonAsync("/api/account/student", body));
        Assert.All(attempts, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fixture.MobileToken(subject, "wrong-client"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/account")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fixture.MobileToken(subject, "mobile-fixture"));
        var mobileProfile = await client.GetFromJsonAsync<JsonElement>("/api/account");
        fixture.UserInfo.Available = false;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/account")).StatusCode);
        fixture.UserInfo.Available = true;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fixture.Token(subject, true));
        var first = await attempts[0].Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(first.GetProperty("id").GetGuid(), mobileProfile.GetProperty("id").GetGuid());
        var second = await attempts[1].Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(first.GetProperty("id").GetGuid(), second.GetProperty("id").GetGuid());
        var issuedWebCredential = client.DefaultRequestHeaders.Authorization;
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/account")).StatusCode);
        client.DefaultRequestHeaders.Authorization = issuedWebCredential;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/account")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync("/api/account",
            new { displayName = "Changed", role = "teacher" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync("/api/account",
            new { displayName = "   " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync("/api/account",
            new { displayName = "Changed", id = Guid.NewGuid(), email = "other@example.test" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync($"/api/account/{Guid.NewGuid()}", new { displayName = "Changed" })).StatusCode);
        var profile = await client.PatchAsJsonAsync("/api/account", new { displayName = "Changed" });
        Assert.Equal("Changed", (await profile.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayName").GetString());
        var learner = subject;
        var learnerId = first.GetProperty("id").GetGuid();
        subject = Guid.NewGuid().ToString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fixture.Token(subject, true, email: learner + "@example.test"));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/account/student", body)).StatusCode);
        var collision = await client.GetFromJsonAsync<JsonElement>("/api/account");
        Assert.Equal("needsOnboarding", collision.GetProperty("status").GetString());
        subject = await fixture.AddTeacherAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fixture.Token(subject, true));
        var teacherProfile = await client.GetFromJsonAsync<JsonElement>("/api/account");
        Assert.Equal("teacher", teacherProfile.GetProperty("role").GetString());
        Assert.NotEqual(learnerId, teacherProfile.GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/account/student", body)).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/account")).StatusCode);
        subject = learner;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fixture.Token(subject));
        var restoredProfile = await client.GetFromJsonAsync<JsonElement>("/api/account");
        Assert.Equal(learnerId, restoredProfile.GetProperty("id").GetGuid());
        Assert.Equal("Changed", restoredProfile.GetProperty("displayName").GetString());
    }
}
