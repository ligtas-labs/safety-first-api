using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace SafetyFirst.Api.Tests;

[Collection(ApiTestHost.CollectionName)]
public sealed class OrganizationEndpointTests
{
    [LocalPostgresFact]
    public async Task Manager_replacement_revokes_old_link_and_grants_access_to_verified_invitee()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var school = await fixture.AddOrganizationAsync();
        var invitee = Guid.NewGuid().ToString();
        var address = new { email = invitee + "@example.test" };
        var path = $"/api/organization/{school}/manager-invitations";
        fixture.SignIn(await fixture.AddTeacherAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.Client.PostAsJsonAsync(path, address)).StatusCode);
        fixture.SignIn("platform-admin-fixture");
        Assert.Equal(HttpStatusCode.Accepted, (await fixture.Client.PostAsJsonAsync(path, address)).StatusCode);
        var oldToken = fixture.Delivery.Code;
        Assert.Equal(HttpStatusCode.Accepted, (await fixture.Client.PostAsJsonAsync(path, address)).StatusCode);
        var replacement = fixture.Delivery.Code;
        fixture.SignIn(invitee);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.Client.PostAsJsonAsync(
            "/api/organization/invitations/accept", new { token = oldToken })).StatusCode);
        for (var retry = 0; retry < 2; retry++)
            Assert.Equal(HttpStatusCode.NoContent, (await fixture.Client.PostAsJsonAsync(
                "/api/organization/invitations/accept", new { token = replacement })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client.GetAsync("/api/organization/directory")).StatusCode);
    }

    [LocalPostgresFact]
    public async Task Suspension_blocks_existing_school_sessions_and_can_be_reversed()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var (manager, organizationId) = await fixture.AddManagerAsync();
        var (otherManager, _) = await fixture.AddManagerAsync();
        var student = await fixture.AddStudentAsync(organizationId, "Suspension fixture");
        var statusRoute = $"/api/organization/{organizationId}/status";
        var disable = new { disabled = true };

        fixture.SignIn(manager);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.Client.PatchAsJsonAsync(statusRoute, disable)).StatusCode);
        fixture.SignIn("platform-admin-fixture");
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Client.PatchAsJsonAsync(statusRoute, disable)).StatusCode);
        fixture.SignIn(manager);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.Client.GetAsync("/api/organization/directory")).StatusCode);
        fixture.SignIn(student);
        var account = await fixture.Client.GetFromJsonAsync<JsonElement>("/api/account");
        Assert.Equal("schoolDisabled", account.GetProperty("status").GetString());
        fixture.SignIn(otherManager);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client.GetAsync("/api/organization/directory")).StatusCode);
        fixture.SignIn("platform-admin-fixture");
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Client.PatchAsJsonAsync(statusRoute, new { disabled = false })).StatusCode);
        fixture.SignIn(manager);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client.GetAsync("/api/organization/directory")).StatusCode);
    }

    [LocalPostgresFact]
    public async Task School_registration_requires_platform_authority()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        fixture.SignIn(await fixture.AddTeacherAsync("Unaffiliated teacher"));
        var response = await fixture.Client.PostAsJsonAsync("/api/organization",
            new { name = "Synthetic school", description = "Synthetic fixture" });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [LocalPostgresFact]
    public async Task Directory_and_invitations_enforce_manager_access()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var client = fixture.Client;
        var (teacher, organizationId) = await fixture.AddManagerAsync();
        var student = await fixture.AddStudentAsync(organizationId, "Sam");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/organization/directory")).StatusCode);
        fixture.SignIn(teacher);
        var courseId = await fixture.AddCourseAsync("Class A");
        var classroom = await fixture.AddClassAsync(courseId, ApiTestHost.Today, ApiTestHost.Today.AddDays(7));
        await fixture.ApproveEnrollmentAsync(teacher, student, classroom);
        fixture.SignIn(teacher);
        var directory = await client.GetFromJsonAsync<JsonElement>("/api/organization/directory");
        Assert.Equal("Sam", directory.GetProperty("classes")[0].GetProperty("roster")[0].GetProperty("displayName").GetString());
        var invitedSubject = await fixture.AddTeacherAsync("Invited teacher");
        var invitedEmail = invitedSubject + "@example.test";
        var invitation = await client.PostAsJsonAsync("/api/organization/invitations", new { email = invitedEmail });
        Assert.Equal(HttpStatusCode.Accepted, invitation.StatusCode);
        Assert.Equal(invitedEmail, fixture.Delivery.Recipient);
        var accept = new { token = fixture.Delivery.Code };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/organization/invitations/accept", accept)).StatusCode);
        fixture.SignIn(invitedSubject);
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/organization/invitations/accept", accept)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/organization/directory")).StatusCode);
    }
}
