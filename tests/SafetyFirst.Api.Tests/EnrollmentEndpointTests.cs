using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SafetyFirst.Api.Data;

namespace SafetyFirst.Api.Tests;

[Collection(ApiTestHost.CollectionName)]
public sealed class EnrollmentEndpointTests
{
    [LocalPostgresFact]
    public async Task Bulk_enrollment_decisions_roll_back_when_any_enrollment_is_ineligible()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var client = fixture.Client;
        var (manager, school) = await fixture.AddManagerAsync();
        var course = await fixture.AddCourseAsync("Batch decisions");
        var teacher = await fixture.InviteTeacherAsync(manager);
        fixture.SignIn(teacher);
        var classroom = await fixture.AddClassAsync(course, ApiTestHost.Today, ApiTestHost.Today.AddDays(7));
        var classId = classroom.GetProperty("id").GetGuid();
        var code = classroom.GetProperty("joinCode").GetString();
        foreach (var name in new[] { "First learner", "Second learner" })
        {
            await fixture.AddStudentAsync(school, name);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/classes/join", new { code })).StatusCode);
        }

        fixture.SignIn(teacher);
        var before = (await client.GetFromJsonAsync<JsonElement>("/api/classes"))[0];
        var ids = before.GetProperty("requests").EnumerateArray().Select(e => e.GetProperty("id").GetGuid()).ToArray();
        var url = $"/api/classes/{classId}/enrollments/batch";
        var conflict = await client.PostAsJsonAsync(url, new { enrollmentIds = new[] { ids[0], Guid.NewGuid() }, action = "approve" });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var unchanged = (await client.GetFromJsonAsync<JsonElement>("/api/classes"))[0];
        Assert.Equal(2, unchanged.GetProperty("requests").GetArrayLength());
        Assert.Empty(unchanged.GetProperty("roster").EnumerateArray());

        var success = await client.PostAsJsonAsync(url, new { enrollmentIds = ids, action = "approve" });
        Assert.Equal(HttpStatusCode.NoContent, success.StatusCode);
        var approved = (await client.GetFromJsonAsync<JsonElement>("/api/classes"))[0];
        Assert.Equal(2, approved.GetProperty("roster").GetArrayLength());
        Assert.Empty(approved.GetProperty("requests").EnumerateArray());
    }

    [LocalPostgresFact]
    public async Task Class_codes_and_enrollment_decisions_enforce_current_membership()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var client = fixture.Client;
        var (manager, organizationId) = await fixture.AddManagerAsync();
        var today = ApiTestHost.Today;
        var initialCourseId = await fixture.AddCourseAsync("Class A");
        var teacher = await fixture.InviteTeacherAsync(manager);
        fixture.SignIn(teacher);
        var classroom = await fixture.AddClassAsync(initialCourseId, today, today.AddDays(7));
        var code = classroom.GetProperty("joinCode").GetString();
        await fixture.AddStudentAsync(await fixture.AddOrganizationAsync(), "Outside learner");
        var learnerId = (await client.GetFromJsonAsync<JsonElement>("/api/account")).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes/join", new { code })).StatusCode);
        fixture.SignIn(teacher);
        var teacherProfile = await client.GetFromJsonAsync<JsonElement>("/api/account");
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
        var approvedStudent = Guid.NewGuid().ToString();
        fixture.SignIn(approvedStudent);
        var secondRegistration = await client.PostAsJsonAsync("/api/account/student",
            new { organizationId, displayName = "Sam" });
        Assert.Equal(HttpStatusCode.OK, secondRegistration.StatusCode);
        var secondStudent = await client.GetFromJsonAsync<JsonElement>("/api/account");
        Assert.Equal("Sam", secondStudent.GetProperty("displayName").GetString());
        Assert.NotEqual(learnerId, secondStudent.GetProperty("id").GetGuid());
        Assert.NotEqual(teacherProfile.GetProperty("id").GetGuid(), secondStudent.GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/classes", new { name = "Reserved", term = "1" })).StatusCode);
        var joins = await Task.WhenAll(
            client.PostAsJsonAsync("/api/classes/join", new { code }),
            client.PostAsJsonAsync("/api/classes/join", new { code }));
        foreach (var join in joins)
        {
            Assert.Equal(HttpStatusCode.OK, join.StatusCode);
            Assert.Equal("pending", (await join.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        }
        fixture.SignIn(teacher);
        var ownClasses = await client.GetFromJsonAsync<JsonElement>("/api/classes");
        Assert.Equal(code, ownClasses[0].GetProperty("joinCode").GetString());
        var request = Assert.Single(ownClasses[0].GetProperty("requests").EnumerateArray()).GetProperty("id").GetGuid();
        var classId = classroom.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/classes/{classId}/enrollments/{request}/approve", null)).StatusCode);
        var roster = (await client.GetFromJsonAsync<JsonElement>("/api/classes"))[0].GetProperty("roster");
        Assert.Equal("Sam", Assert.Single(roster.EnumerateArray()).GetProperty("displayName").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/classes/{classId}/enrollments/{request}/deny", null)).StatusCode);
        var replaced = await client.PostAsync($"/api/classes/{classId}/join-code", null);
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        var replacement = await replaced.Content.ReadFromJsonAsync<JsonElement>();
        var newCode = replacement.GetProperty("joinCode").GetString();
        var refreshedClasses = await client.GetFromJsonAsync<JsonElement>("/api/classes");
        Assert.Equal(newCode, refreshedClasses[0].GetProperty("joinCode").GetString());
        Assert.Equal(code, newCode);
        var learnerInCampus = Guid.NewGuid().ToString();
        fixture.SignIn(learnerInCampus);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/account/student",
            new { organizationId, displayName = "New learner" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/classes/{classId}/join-code", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/classes/join", new { code = newCode })).StatusCode);
        var studentClasses = await client.GetFromJsonAsync<JsonElement>("/api/classes");
        Assert.False(studentClasses[0].TryGetProperty("joinCode", out _));
        Assert.Equal("Invited teacher", studentClasses[0].GetProperty("teacherName").GetString());
        fixture.SignIn(teacher);
        var firstOfferingResult = await fixture.AddClassAsync(initialCourseId, today, today.AddDays(30), "749");
        var secondOfferingResult = await fixture.AddClassAsync(initialCourseId, today, today.AddDays(30), "750");
        var offeringCode = firstOfferingResult.GetProperty("joinCode").GetString();
        Assert.Matches($"^CAM-{today.Year}-[A-Z2-9]{{8}}$", offeringCode!);
        Assert.NotEqual(offeringCode, secondOfferingResult.GetProperty("joinCode").GetString());
        var offeringId = firstOfferingResult.GetProperty("id").GetGuid();
        var rotation = await client.PostAsync($"/api/classes/{offeringId}/join-code?replace=true", null);
        Assert.Equal(HttpStatusCode.OK, rotation.StatusCode);
        var rotatedCode = (await rotation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("joinCode").GetString();
        Assert.NotEqual(offeringCode, rotatedCode);
        fixture.SignIn(learnerInCampus);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes/join", new { code = offeringCode })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/classes/join",
            new { code = $" {rotatedCode!.ToLowerInvariant()} " })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/classes/{classId}/enrollments/{request}/revoke", null)).StatusCode);
        fixture.SignIn(teacher);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/classes/{classId}/enrollments/{request}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/classes/{classId}/enrollments/{request}/approve", null)).StatusCode);
        await db.Set<SafetyFirst.Api.Features.Classes.Classroom>().Where(c => c.Id == offeringId)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.CodeExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        var pending = (await client.GetFromJsonAsync<JsonElement>("/api/classes")).EnumerateArray()
            .Single(row => row.GetProperty("id").GetGuid() == offeringId).GetProperty("requests")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/classes/{classId}/enrollments/{pending}/deny", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/classes/{offeringId}/enrollments/{pending}/deny", null)).StatusCode);
        var revokedClassRotation = await client.PostAsync($"/api/classes/{classId}/join-code?replace=true", null);
        Assert.Equal(HttpStatusCode.OK, revokedClassRotation.StatusCode);
        var currentClassCode = (await revokedClassRotation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("joinCode").GetString();
        Assert.NotEqual(newCode, currentClassCode);
        fixture.SignIn(approvedStudent);
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/classes?enrolledOnly=true")).EnumerateArray());
        Assert.Equal("revoked", (await client.GetFromJsonAsync<JsonElement>("/api/classes"))[0].GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes/join", new { code = newCode })).StatusCode);
        var revokedRetry = await client.PostAsJsonAsync("/api/classes/join", new { code = currentClassCode });
        Assert.Equal(HttpStatusCode.OK, revokedRetry.StatusCode);
        Assert.Equal("pending", (await revokedRetry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/classes?enrolledOnly=true")).EnumerateArray());
        fixture.SignIn(teacher);
        var reopenedClass = (await client.GetFromJsonAsync<JsonElement>("/api/classes")).EnumerateArray()
            .Single(row => row.GetProperty("id").GetGuid() == classId);
        Assert.Empty(reopenedClass.GetProperty("roster").EnumerateArray());
        Assert.Single(reopenedClass.GetProperty("requests").EnumerateArray(), row => row.GetProperty("id").GetGuid() == request);
        fixture.SignIn(learnerInCampus);
        var expiredJoin = await client.PostAsJsonAsync("/api/classes/join", new { code = rotatedCode });
        Assert.Equal(HttpStatusCode.BadRequest, expiredJoin.StatusCode);
        Assert.True((await expiredJoin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("Code", out _));
        fixture.SignIn(teacher);
        var renewal = await client.PostAsync($"/api/classes/{offeringId}/join-code", null);
        Assert.Equal(HttpStatusCode.OK, renewal.StatusCode);
        var renewedCode = (await renewal.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("joinCode").GetString();
        Assert.NotEqual(rotatedCode, renewedCode);
        fixture.SignIn(learnerInCampus);
        var retry = await client.PostAsJsonAsync("/api/classes/join", new { code = renewedCode });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal("pending", (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
    }
}
