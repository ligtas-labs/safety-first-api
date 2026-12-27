using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SafetyFirst.Api.Data;
using Xunit;

namespace SafetyFirst.Api.Tests;

[Collection(ApiTestHost.CollectionName)]
public sealed class ClassEndpointTests
{
    [LocalPostgresFact]
    public async Task Class_schedule_edit_archival_and_republish_respect_ownership()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var client = fixture.Client;
        var (manager, organizationId) = await fixture.AddManagerAsync();
        var today = ApiTestHost.Today;
        var initialCourseId = await fixture.AddCourseAsync("Class A");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/classes",
            new { courseId = initialCourseId, startsOn = today, endsOn = today })).StatusCode);
        var teacher = await fixture.InviteTeacherAsync(manager);
        fixture.SignIn(teacher);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes",
            new { name = "Unlinked class", term = "1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes", new { courseId = initialCourseId })).StatusCode);
        var classroom = await fixture.AddClassAsync(initialCourseId, today, today.AddDays(7));
        var classId = classroom.GetProperty("id").GetGuid();
        var code = classroom.GetProperty("joinCode").GetString();
        var approvedStudent = await fixture.AddStudentAsync(organizationId, "Sam");
        var request = await fixture.ApproveEnrollmentAsync(teacher, approvedStudent, classroom);
        var learnerInCampus = await fixture.AddStudentAsync(organizationId, "New learner");
        var invitedSubject = await fixture.InviteTeacherAsync(manager);
        fixture.SignIn(teacher);
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
        var expired = new { courseId = initialCourseId, startsOn = today.AddDays(-7), endsOn = today.AddDays(-1) };
        var expiredResponse = await client.PostAsJsonAsync("/api/classes", expired);
        Assert.Equal(HttpStatusCode.OK, expiredResponse.StatusCode);
        var expiredClass = await expiredResponse.Content.ReadFromJsonAsync<JsonElement>();
        var expiredId = expiredClass.GetProperty("id").GetGuid();
        var expiredCode = expiredClass.GetProperty("joinCode").GetString();
        var active = await client.GetFromJsonAsync<JsonElement>("/api/classes");
        Assert.DoesNotContain(active.EnumerateArray(), c => c.GetProperty("id").GetGuid() == expiredId);
        Assert.True(await db.Set<SafetyFirst.Api.Features.Classes.Classroom>().AnyAsync(c => c.Id == expiredId));
        fixture.SignIn(learnerInCampus);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes/join", new { code = expiredCode })).StatusCode);
        fixture.SignIn(invitedSubject);

        var classPath = $"/api/classes/{classId}";
        var changes = new { startsOn = today, endsOn = today.AddDays(30), stubCode = "749" };
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync(classPath, changes)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(classPath + "/archive", null)).StatusCode);

        fixture.SignIn(teacher);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync(classPath, new { startsOn = today })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PatchAsJsonAsync(classPath, changes)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PatchAsJsonAsync(classPath, new { stubCode = "750" })).StatusCode);
        var editedClass = (await client.GetFromJsonAsync<JsonElement>("/api/classes"))[0];
        Assert.Equal(changes.startsOn, editedClass.GetProperty("startsOn").Deserialize<DateOnly>());
        Assert.Equal(changes.endsOn, editedClass.GetProperty("endsOn").Deserialize<DateOnly>());
        Assert.Equal("750", editedClass.GetProperty("stubCode").GetString());
        var archives = await Task.WhenAll(
            client.PostAsync(classPath + "/archive", null),
            client.PostAsync(classPath + "/archive", null));
        Assert.Single(archives, response => response.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(archives, response => response.StatusCode == HttpStatusCode.NotFound);
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/classes")).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync(classPath, changes)).StatusCode);
        Assert.True(await db.Set<SafetyFirst.Api.Features.Classes.Enrollment>().AnyAsync(e => e.Id == request && e.Status == "approved"));
        fixture.SignIn(learnerInCampus);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes/join", new { code })).StatusCode);

        fixture.SignIn(teacher);
        var archivedList = await client.GetFromJsonAsync<JsonElement>("/api/classes?archived=true");
        var archivedClass = Assert.Single(archivedList.EnumerateArray(), row => row.GetProperty("id").GetGuid() == classId);
        Assert.True(archivedClass.GetProperty("archived").GetBoolean());
        Assert.False(archivedClass.TryGetProperty("joinCode", out _));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/classes/{expiredId}/republish", new { })).StatusCode);
        fixture.SignIn(learnerInCampus);
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/classes?archived=true")).GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(classPath + "/republish", new { })).StatusCode);
        fixture.SignIn(approvedStudent);
        var studentArchive = await client.GetFromJsonAsync<JsonElement>("/api/classes?archived=true");
        Assert.Equal(classId, Assert.Single(studentArchive.EnumerateArray()).GetProperty("id").GetGuid());
        fixture.SignIn(teacher);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(classPath + "/republish", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync($"/api/classes/{expiredId}/republish",
            new { endsOn = today.AddDays(30) })).StatusCode);
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/classes?archived=true")).GetArrayLength());

        var anotherClass = await fixture.AddClassAsync(initialCourseId, today, today.AddDays(7));
        var anotherId = anotherClass.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PatchAsJsonAsync($"/api/classes/{anotherId}",
            new { stubCode = " 750 " })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PatchAsJsonAsync(classPath,
            new { stubCode = " section-a " })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/classes",
            new { courseId = initialCourseId, startsOn = today, endsOn = today.AddDays(7), stubCode = "SECTION-A" })).StatusCode);
        fixture.SignIn(manager);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PatchAsJsonAsync($"/api/courses/{initialCourseId}",
            new { title = "Renamed course" })).StatusCode);
        fixture.SignIn(teacher);
        var renamedClasses = (await client.GetFromJsonAsync<JsonElement>("/api/classes")).EnumerateArray().ToArray();
        var renamed = Assert.Single(renamedClasses, row => row.GetProperty("id").GetGuid() == classId);
        Assert.Equal("Renamed course", renamed.GetProperty("name").GetString());
        Assert.Equal("SECTION-A", renamed.GetProperty("stubCode").GetString());
        var unchanged = Assert.Single(renamedClasses, row => row.GetProperty("id").GetGuid() == anotherId);
        Assert.Null(unchanged.GetProperty("stubCode").GetString());

        var legacy = await fixture.AddClassAsync(initialCourseId, today, today.AddDays(7));
        var legacyId = legacy.GetProperty("id").GetGuid();
        var legacyCode = legacy.GetProperty("joinCode").GetString();
        fixture.SignIn(learnerInCampus);
        await db.Set<SafetyFirst.Api.Features.Classes.Classroom>().Where(c => c.Id == legacyId)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.CourseId, (Guid?)null));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes/join", new { code = legacyCode })).StatusCode);
        fixture.SignIn(teacher);
        var legacyPath = $"/api/classes/{legacyId}";
        Assert.DoesNotContain((await client.GetFromJsonAsync<JsonElement>("/api/classes")).EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == legacyId);
        Assert.Contains((await client.GetFromJsonAsync<JsonElement>("/api/classes?archived=true")).EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == legacyId);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync(legacyPath, changes)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(legacyPath + "/republish", new { })).StatusCode);
    }
}
