using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SafetyFirst.Api.Data;
using Xunit;

namespace SafetyFirst.Api.Tests;

[Collection(ApiTestHost.CollectionName)]
public sealed class OrganizationEndpointTests
{
    [LocalPostgresFact]
    public async Task Configured_invitation_template_receives_variables_without_attachments()
    {
        await using var fixture = await ApiTestHost.StartAsync(invitationTemplateId: "account-invitation");
        var (manager, _) = await fixture.AddManagerAsync();
        fixture.SignIn(manager);
        var result = await fixture.Client.PostAsJsonAsync("/api/organization/invitations",
            new { email = "teacher@example.test" });

        Assert.Equal(HttpStatusCode.Accepted, result.StatusCode);
        Assert.Null(fixture.Delivery.Html);
        var template = fixture.Delivery.Template!.Value;
        Assert.Equal("account-invitation", template.GetProperty("id").GetString());
        var variables = template.GetProperty("variables");
        Assert.Equal("Campus", variables.GetProperty("ORGANIZATION_NAME").GetString());
        Assert.Equal("Teacher", variables.GetProperty("INVITATION_ROLE").GetString());
        Assert.StartsWith("https://web.example.test/invite#token=", variables.GetProperty("INVITATION_URL").GetString());
        Assert.Null(fixture.Delivery.Logo);

        var school = await fixture.AddOrganizationAsync();
        fixture.SignIn("platform-admin-fixture");
        Assert.Equal(HttpStatusCode.Accepted, (await fixture.Client.PostAsJsonAsync(
            $"/api/organization/{school}/manager-invitations", new { email = "moderator@example.test" })).StatusCode);
        template = fixture.Delivery.Template!.Value;
        Assert.Equal("account-invitation", template.GetProperty("id").GetString());
        Assert.Equal("Organization Moderator", template.GetProperty("variables").GetProperty("INVITATION_ROLE").GetString());
    }

    [LocalPostgresFact]
    public async Task Invitation_preview_prefills_only_for_a_valid_link_and_email_uses_the_published_template()
    {
        await using var fixture = await ApiTestHost.StartAsync("http://localhost:5173", "Development");
        var (manager, _) = await fixture.AddManagerAsync();
        fixture.SignIn(manager);
        const string email = "prefilled@example.test";
        Assert.Equal(HttpStatusCode.Accepted, (await fixture.Client.PostAsJsonAsync("/api/organization/invitations", new { email })).StatusCode);
        var token = fixture.Delivery.Code;
        Assert.Equal("account-invitation", fixture.Delivery.Alias);
        Assert.Null(fixture.Delivery.Logo);

        fixture.Client.DefaultRequestHeaders.Authorization = null;
        const string preview = "/api/organization/invitations/preview";
        var response = await fixture.Client.PostAsJsonAsync(preview, new { token });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var details = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(email, details.GetProperty("email").GetString());
        Assert.Equal("Teacher", details.GetProperty("role").GetString());
        Assert.False(details.GetProperty("accepted").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Client.PostAsJsonAsync(preview, new { token = new string('0', 64) })).StatusCode);
        const string accept = "/api/organization/invitations/accept";
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.PostAsJsonAsync(accept, new { token })).StatusCode);
        fixture.Client.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Token("prefilled", verified: false));
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.Client.PostAsJsonAsync(accept, new { token })).StatusCode);
        fixture.SignIn("prefilled");
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Client.PostAsJsonAsync(accept, new { token })).StatusCode);
    }

    [LocalPostgresFact]
    public async Task Teacher_invitation_reports_an_invalid_sender_without_contacting_the_provider()
    {
        await using var fixture = await ApiTestHost.StartAsync(fromEmail: "mail.example.test");
        var (manager, school) = await fixture.AddManagerAsync();
        fixture.SignIn(manager);
        var response = await fixture.Client.PostAsJsonAsync("/api/organization/invitations", new { email = "teacher@example.test" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("verified Resend domain", problem.GetProperty("detail").GetString());
        Assert.Null(fixture.Delivery.Recipient);
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
        Assert.False(await db.TeacherInvitations.AnyAsync(invite => invite.OrganizationId == school && !invite.IsManager));
    }

    [LocalPostgresFact]
    public async Task Teacher_invitation_accepts_loopback_http_only_in_development()
    {
        const string loopback = "http://localhost:5173";
        var address = new { email = "localhost-teacher@example.test" };
        const string invitations = "/api/organization/invitations";

        await using (var production = await ApiTestHost.StartAsync(loopback))
        {
            var (manager, _) = await production.AddManagerAsync();
            production.SignIn(manager);
            var response = await production.Client.PostAsJsonAsync(invitations, address);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Contains("invitation URL", problem.GetProperty("detail").GetString());
            Assert.Null(production.Delivery.Recipient);
        }

        await using var development = await ApiTestHost.StartAsync(loopback, "Development");
        var (localManager, _) = await development.AddManagerAsync();
        development.SignIn(localManager);
        Assert.Equal(HttpStatusCode.Accepted, (await development.Client.PostAsJsonAsync(invitations, address)).StatusCode);
        Assert.Equal(address.email, development.Delivery.Recipient);
        Assert.Contains(loopback + "/invite#token=", development.Delivery.Variable("INVITATION_URL"));
    }

    [LocalPostgresFact]
    public async Task Organization_details_are_manager_scoped_and_exclude_directory_data()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var (manager, school) = await fixture.AddManagerAsync();
        var teacher = await fixture.InviteTeacherAsync(manager);
        const string details = "/api/organization/details";

        fixture.SignIn(teacher);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.Client.GetAsync(details)).StatusCode);

        fixture.SignIn(manager);
        var organization = await fixture.Client.GetFromJsonAsync<JsonElement>(details);
        Assert.Equal(school, organization.GetProperty("id").GetGuid());
        Assert.True(organization.TryGetProperty("name", out _));
        Assert.True(organization.TryGetProperty("description", out _));
        Assert.False(organization.TryGetProperty("people", out _));
        Assert.False(organization.TryGetProperty("classes", out _));
    }

    [LocalPostgresFact]
    public async Task Organization_catalog_pages_schools_and_returns_assigned_managers_for_superadmins()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var (manager, school) = await fixture.AddManagerAsync();
        await fixture.InviteTeacherAsync(manager);
        await fixture.AddStudentAsync(school, "Learner");
        const string catalog = "/api/organization/catalog?offset=0&limit=50";
        fixture.SignIn(manager);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.Client.GetAsync(catalog)).StatusCode);
        fixture.SignIn("platform-admin-fixture");
        var page = await fixture.Client.GetFromJsonAsync<JsonElement>(catalog);
        var item = page.GetProperty("items").EnumerateArray()
            .Single(o => o.GetProperty("id").GetGuid() == school);
        Assert.Equal("Teacher", item.GetProperty("managers")[0].GetProperty("name").GetString());
        Assert.Equal(1, item.GetProperty("activeTeachers").GetInt32());
        Assert.Equal(1, item.GetProperty("activeStudents").GetInt32());
        Assert.True(item.GetProperty("createdAt").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddMinutes(-5));
        var filtered = await fixture.Client.GetFromJsonAsync<JsonElement>(
            "/api/organization/catalog?search=clearly-missing-school&status=active");
        Assert.Equal(0, filtered.GetProperty("total").GetInt32());
        Assert.Equal(50, page.GetProperty("limit").GetInt32());
        var nextPage = await fixture.Client.GetFromJsonAsync<JsonElement>("/api/organization/catalog?offset=1&limit=1");
        Assert.Equal(1, nextPage.GetProperty("offset").GetInt32());
        Assert.True(nextPage.GetProperty("items").GetArrayLength() <= 1);
    }

    [LocalPostgresFact]
    public async Task Managers_can_deactivate_students_at_their_school_only()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var (manager, school) = await fixture.AddManagerAsync();
        var (otherManager, _) = await fixture.AddManagerAsync();
        var student = await fixture.AddStudentAsync(school, "Learner");
        var studentAccount = await fixture.Client.GetFromJsonAsync<JsonElement>("/api/account");
        var url = $"/api/organization/members/{studentAccount.GetProperty("id").GetGuid()}/status";
        fixture.SignIn(otherManager);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Client.PatchAsJsonAsync(url, new { disabled = true })).StatusCode);
        fixture.SignIn("platform-admin-fixture");
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.Client.GetAsync("/api/organization/members")).StatusCode);
        fixture.SignIn(manager);
        var members = await fixture.Client.GetFromJsonAsync<JsonElement>("/api/organization/members");
        Assert.Equal(1, members.GetProperty("total").GetInt32());
        Assert.DoesNotContain(members.GetProperty("items").EnumerateArray(), item => item.GetProperty("isManager").GetBoolean());
        Assert.Contains(members.GetProperty("items").EnumerateArray(), item =>
            item.GetProperty("displayName").GetString() == "Learner" && item.GetProperty("role").GetString() == "student");
        var filtered = await fixture.Client.GetFromJsonAsync<JsonElement>(
            "/api/organization/members?search=learner&role=student&status=active&sort=joined&direction=desc");
        Assert.Equal(1, filtered.GetProperty("total").GetInt32());
        Assert.True(filtered.GetProperty("items")[0].GetProperty("joinedAt").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddMinutes(-5));
        var before = await fixture.Client.GetFromJsonAsync<JsonElement>("/api/organization/activity");
        Assert.Equal(1, before.GetProperty("activeStudents").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Client.PatchAsJsonAsync(url, new { disabled = true })).StatusCode);
        var after = await fixture.Client.GetFromJsonAsync<JsonElement>("/api/organization/activity");
        Assert.Equal(0, after.GetProperty("activeStudents").GetInt32());
        fixture.SignIn(student);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.Client.GetAsync("/api/classes")).StatusCode);
        fixture.SignIn(manager);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Client.PatchAsJsonAsync(url, new { disabled = false })).StatusCode);
        fixture.SignIn(student);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client.GetAsync("/api/classes")).StatusCode);
    }

    [LocalPostgresFact]
    public async Task Bulk_member_access_rolls_back_when_any_member_is_outside_the_school()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var (manager, school) = await fixture.AddManagerAsync();
        var externalSchool = await fixture.AddOrganizationAsync();
        await fixture.AddStudentAsync(externalSchool, "Outside learner");
        var externalId = (await fixture.Client.GetFromJsonAsync<JsonElement>("/api/account")).GetProperty("id").GetGuid();
        await fixture.AddStudentAsync(school, "First learner");
        var first = (await fixture.Client.GetFromJsonAsync<JsonElement>("/api/account")).GetProperty("id").GetGuid();
        await fixture.AddStudentAsync(school, "Second learner");
        var second = (await fixture.Client.GetFromJsonAsync<JsonElement>("/api/account")).GetProperty("id").GetGuid();

        fixture.SignIn(manager);
        const string url = "/api/organization/members/status";
        var invalid = await fixture.Client.PatchAsJsonAsync(url, new { userIds = new[] { first, externalId }, disabled = true });
        Assert.Equal(HttpStatusCode.Conflict, invalid.StatusCode);
        var stillActive = await fixture.Client.GetFromJsonAsync<JsonElement>("/api/organization/members?role=student&status=active");
        Assert.Equal(2, stillActive.GetProperty("total").GetInt32());

        var validIds = new[] { first, second };
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Client.PatchAsJsonAsync(url, new { userIds = validIds, disabled = true })).StatusCode);
        var inactive = await fixture.Client.GetFromJsonAsync<JsonElement>("/api/organization/members?role=student&status=inactive");
        Assert.Equal(2, inactive.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Client.PatchAsJsonAsync(url, new { userIds = validIds, disabled = false })).StatusCode);
    }

    [LocalPostgresFact]
    public async Task Published_reset_template_preserves_the_signed_link()
    {
        await using var fixture = await ApiTestHost.StartAsync(resetTemplateId: "password-reset");
        const string payload = """
            {"event_id":"reset","event_type":"send.magic_link","user":{"email":"otp@example.test"},"event_data":{"link_type":"forget-password","link_url":"https://auth.example.test/?a=1&b=2"}}
            """;
        using var signed = fixture.AuthEmailWebhook(payload);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client.SendAsync(signed)).StatusCode);
        Assert.Null(fixture.Delivery.Html);
        Assert.Null(fixture.Delivery.Logo);
        var template = fixture.Delivery.Template!.Value;
        Assert.Equal("password-reset", template.GetProperty("id").GetString());
        Assert.Equal("https://auth.example.test/?a=1&b=2", template.GetProperty("variables").GetProperty("LINK_URL").GetString());
    }

    [LocalPostgresFact]
    public async Task Pending_request_can_be_retried_but_declined_request_returns_conflict()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var (moderator, school) = await fixture.AddManagerAsync();
        var teacher = Guid.NewGuid().ToString();
        const string requests = "/api/organization/teacher-requests";
        fixture.SignIn(teacher);
        Assert.Equal(HttpStatusCode.Accepted, (await fixture.Client.PostAsJsonAsync(requests, new { organizationId = school })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client.PostAsJsonAsync(requests, new { organizationId = school })).StatusCode);
        fixture.SignIn(moderator);
        var list = await fixture.Client.GetFromJsonAsync<JsonElement>(requests);
        var teacherId = list[0].GetProperty("userId").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Client.PatchAsJsonAsync($"{requests}/{teacherId}", new { approved = false })).StatusCode);
        Assert.Equal(teacher + "@example.test", fixture.Delivery.Recipient);
        Assert.Equal("teacher-request-declined", fixture.Delivery.Alias);
        fixture.SignIn(teacher);
        var retry = await fixture.Client.PostAsJsonAsync(requests, new { organizationId = school });
        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        var problem = await retry.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("This request was declined", problem.GetProperty("detail").GetString());
        Assert.Equal("teacher-request-declined", fixture.Delivery.Alias);
    }

    [LocalPostgresFact]
    public async Task Signed_auth_email_is_branded_and_unsigned_requests_are_rejected()
    {
        await using var fixture = await ApiTestHost.StartAsync("http://localhost:5173", "Development");
        const string payload = """
            {"event_id":"fixture-otp","event_type":"send.otp","user":{"email":"otp@example.test"},"event_data":{"otp_code":"123456"}}
            """;
        using var request = fixture.AuthEmailWebhook(payload);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client.SendAsync(request)).StatusCode);
        Assert.Equal("otp@example.test", fixture.Delivery.Recipient);
        Assert.Equal("sign-in-code", fixture.Delivery.Alias);
        Assert.Null(fixture.Delivery.Logo);
        Assert.Equal("123456", fixture.Delivery.Variable("OTP_CODE"));
        foreach (var (purpose, alias) in new[] { ("sign-in", "sign-in"), ("email-verification", "email-verification"), ("forget-password", "password-reset") })
        {
            foreach (var otp in new[] { true, false })
            {
                var body = JsonSerializer.Serialize(new
                {
                    event_id = Guid.NewGuid().ToString(),
                    event_type = otp ? "send.otp" : "send.magic_link",
                    user = new { email = "otp@example.test" },
                    event_data = new Dictionary<string, string>
                    {
                        [otp ? "otp_type" : "link_type"] = purpose,
                        [otp ? "otp_code" : "link_url"] = otp ? "012345" : "https://auth.example.test/?a=1&b=2"
                    }
                });
                using var signed = fixture.AuthEmailWebhook(body);
                Assert.Equal(HttpStatusCode.OK, (await fixture.Client.SendAsync(signed)).StatusCode);
                Assert.Equal(otp ? alias + "-code" : alias == "sign-in" ? "magic-link" : alias, fixture.Delivery.Alias);
                Assert.Equal(otp ? "012345" : "https://auth.example.test/?a=1&b=2", fixture.Delivery.Variable(otp ? "OTP_CODE" : "LINK_URL"));
            }
        }
        using var unsigned = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.PostAsync("/api/auth/email-webhook", unsigned)).StatusCode);
    }

    [LocalPostgresFact]
    public async Task Teacher_requests_and_suspension_are_scoped_to_the_managers_school()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var (manager, school) = await fixture.AddManagerAsync();
        var (otherManager, _) = await fixture.AddManagerAsync();
        var teacher = Guid.NewGuid().ToString();
        const string requests = "/api/organization/teacher-requests";
        fixture.SignIn(teacher);
        Assert.Equal(HttpStatusCode.Accepted, (await fixture.Client.PostAsJsonAsync(requests, new { organizationId = school })).StatusCode);
        Assert.Equal(manager + "@example.test", fixture.Delivery.Recipient);
        Assert.Equal("teacher-join-request", fixture.Delivery.Alias);
        Assert.Equal("https://web.example.test/organization/requests", fixture.Delivery.Variable("REQUESTS_URL"));
        fixture.SignIn(manager);
        var list = await fixture.Client.GetFromJsonAsync<JsonElement>(requests);
        var teacherId = list[0].GetProperty("userId").GetGuid();
        fixture.SignIn(otherManager);
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Client.PatchAsJsonAsync($"{requests}/{teacherId}", new { approved = true })).StatusCode);
        fixture.SignIn(manager);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Client.PatchAsJsonAsync($"{requests}/{teacherId}", new { approved = true })).StatusCode);
        Assert.Equal(teacher + "@example.test", fixture.Delivery.Recipient);
        Assert.Equal("teacher-request-approved", fixture.Delivery.Alias);
        const string account = "/api/account";
        fixture.SignIn(teacher);
        Assert.Equal("active", (await fixture.Client.GetFromJsonAsync<JsonElement>(account)).GetProperty("status").GetString());
        var status = $"/api/organization/teachers/{teacherId}/status";
        fixture.SignIn(manager);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Client.PatchAsJsonAsync(status, new { disabled = true })).StatusCode);
        fixture.SignIn(teacher);
        Assert.Equal("teacherSuspended", (await fixture.Client.GetFromJsonAsync<JsonElement>(account)).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.Client.GetAsync("/api/courses")).StatusCode);
        fixture.SignIn(manager);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Client.PatchAsJsonAsync(status, new { disabled = false })).StatusCode);
        fixture.SignIn(teacher);
        Assert.Equal("active", (await fixture.Client.GetFromJsonAsync<JsonElement>(account)).GetProperty("status").GetString());
    }

    [LocalPostgresFact]
    public async Task Teacher_reinvites_count_once_and_acceptance_clears_the_pending_count()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var client = fixture.Client;
        var (moderator, _) = await fixture.AddManagerAsync();
        var invitee = Guid.NewGuid().ToString();
        var address = new { email = invitee + "@example.test" };
        const string path = "/api/organization/invitations";
        const string activity = "/api/organization/activity";
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync(path, address)).StatusCode);
        var original = fixture.Delivery.Code;
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync(path,
            new { email = address.email.ToUpperInvariant() })).StatusCode);
        var latest = fixture.Delivery.Code;
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>(activity)).GetProperty("pendingInvitations").GetInt32());
        fixture.SignIn(invitee);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(path + "/accept", new { token = original })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(path + "/accept", new { token = latest })).StatusCode);
        fixture.SignIn(moderator);
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>(activity)).GetProperty("pendingInvitations").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(path, address)).StatusCode);
    }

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
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.Client.GetAsync("/api/organization/manager-invitations")).StatusCode);
        fixture.SignIn("platform-admin-fixture");
        Assert.Equal(HttpStatusCode.Accepted, (await fixture.Client.PostAsJsonAsync(path, address)).StatusCode);
        var oldToken = fixture.Delivery.Code;
        Assert.Equal(HttpStatusCode.Accepted, (await fixture.Client.PostAsJsonAsync(path, address)).StatusCode);
        var replacement = fixture.Delivery.Code;
        var page = await fixture.Client.GetFromJsonAsync<JsonElement>("/api/organization/manager-invitations?limit=50");
        var matches = page.GetProperty("items").EnumerateArray()
            .Where(i => i.GetProperty("organizationId").GetGuid() == school).ToArray();
        Assert.Equal(2, matches.Length);
        Assert.All(matches, i => Assert.Equal("Test school", i.GetProperty("organizationName").GetString()));
        Assert.Contains(matches, i => i.GetProperty("status").GetString() == "pending");
        Assert.Contains(matches, i => i.GetProperty("status").GetString() == "revoked");
        Assert.All(matches, i => Assert.True(i.GetProperty("sentAt").GetDateTimeOffset() < i.GetProperty("expiresAt").GetDateTimeOffset()));
        var filtered = await fixture.Client.GetFromJsonAsync<JsonElement>(
            $"/api/organization/manager-invitations?search={invitee}&status=pending");
        Assert.Equal(1, filtered.GetProperty("total").GetInt32());
        fixture.SignIn(invitee);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.Client.PostAsJsonAsync(
            "/api/organization/invitations/accept", new { token = oldToken })).StatusCode);
        for (var retry = 0; retry < 2; retry++)
            Assert.Equal(HttpStatusCode.NoContent, (await fixture.Client.PostAsJsonAsync(
                "/api/organization/invitations/accept", new { token = replacement })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client.GetAsync("/api/organization/directory")).StatusCode);
        var account = await fixture.Client.GetFromJsonAsync<JsonElement>("/api/account");
        Assert.Equal("organization_moderator", account.GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.Client.GetAsync("/api/classes")).StatusCode);
    }

    [LocalPostgresFact]
    public async Task Moderator_handover_preserves_access_until_the_verified_replacement_accepts()
    {
        await using var fixture = await ApiTestHost.StartAsync(invitationTemplateId: "account-invitation");
        var client = fixture.Client;
        var (outgoing, school) = await fixture.AddManagerAsync();
        const string account = "/api/account";
        const string details = "/api/organization/details";
        const string accept = "/api/organization/invitations/accept";
        var outgoingId = (await client.GetFromJsonAsync<JsonElement>(account)).GetProperty("id").GetGuid();
        var invite = $"/api/organization/{school}/manager-invitations";
        var incoming = Guid.NewGuid().ToString();
        var handover = new { email = incoming + "@example.test", replacesModeratorId = outgoingId };

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(invite, handover)).StatusCode);
        fixture.SignIn("platform-admin-fixture");
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(invite,
            new { handover.email, replacesModeratorId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync(invite,
            new { email = "superseded@example.test", replacesModeratorId = outgoingId })).StatusCode);
        var superseded = new { token = fixture.Delivery.Code };
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync(invite, handover)).StatusCode);
        var current = new { token = fixture.Delivery.Code };
        Assert.Equal("account-invitation", fixture.Delivery.Template!.Value.GetProperty("id").GetString());

        fixture.SignIn("superseded");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(accept, superseded)).StatusCode);
        fixture.SignIn(outgoing);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(details)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(accept, current)).StatusCode);

        fixture.SignIn(incoming);
        var attempts = await Task.WhenAll(client.PostAsJsonAsync(accept, current), client.PostAsJsonAsync(accept, current));
        Assert.All(attempts, attempt => Assert.Equal(HttpStatusCode.NoContent, attempt.StatusCode));
        Assert.Equal("organization_moderator", (await client.GetFromJsonAsync<JsonElement>(account)).GetProperty("role").GetString());
        Assert.Equal(school, (await client.GetFromJsonAsync<JsonElement>(details)).GetProperty("id").GetGuid());

        fixture.SignIn(outgoing);
        Assert.Equal("teacher", (await client.GetFromJsonAsync<JsonElement>(account)).GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(details)).StatusCode);
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
        Assert.Equal(1, await db.Memberships.CountAsync(m => m.OrganizationId == school && m.IsManager));

        fixture.SignIn("platform-admin-fixture");
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(invite, handover)).StatusCode);
    }

    [LocalPostgresFact]
    public async Task Manager_invitation_expiration_and_concurrent_acceptance_preserve_school_isolation()
    {
        await using var fixture = await ApiTestHost.StartAsync();
        var school = await fixture.AddOrganizationAsync();
        var (otherManager, otherSchool) = await fixture.AddManagerAsync();
        var invitee = Guid.NewGuid().ToString();
        var address = new { email = invitee + "@example.test" };
        const string accept = "/api/organization/invitations/accept";
        var send = $"/api/organization/{school}/manager-invitations";

        fixture.SignIn("platform-admin-fixture");
        Assert.Equal(HttpStatusCode.Accepted, (await fixture.Client.PostAsJsonAsync(send, address)).StatusCode);
        var expiredToken = fixture.Delivery.Code;
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
        await db.TeacherInvitations.Where(i => i.OrganizationId == school && i.Email == address.email)
            .ExecuteUpdateAsync(set => set.SetProperty(i => i.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Client.PostAsJsonAsync(
            "/api/organization/invitations/preview", new { token = expiredToken })).StatusCode);
        var expired = await fixture.Client.GetFromJsonAsync<JsonElement>("/api/organization/manager-invitations?status=expired");
        Assert.Contains(expired.GetProperty("items").EnumerateArray(), item => item.GetProperty("email").GetString() == address.email);
        fixture.SignIn(invitee);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.Client.PostAsJsonAsync(accept, new { token = expiredToken })).StatusCode);

        fixture.SignIn("platform-admin-fixture");
        Assert.Equal(HttpStatusCode.Accepted, (await fixture.Client.PostAsJsonAsync(send, address)).StatusCode);
        var current = new { token = fixture.Delivery.Code };
        fixture.SignIn(otherManager);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.Client.PostAsJsonAsync(accept, current)).StatusCode);

        fixture.SignIn(invitee);
        var attempts = await Task.WhenAll(fixture.Client.PostAsJsonAsync(accept, current), fixture.Client.PostAsJsonAsync(accept, current));
        Assert.All(attempts, result => Assert.Equal(HttpStatusCode.NoContent, result.StatusCode));
        Assert.Equal(1, await db.Memberships.CountAsync(m => m.OrganizationId == school && m.IsManager));
        var details = await fixture.Client.GetFromJsonAsync<JsonElement>("/api/organization/details");
        Assert.Equal(school, details.GetProperty("id").GetGuid());

        fixture.SignIn(otherManager);
        details = await fixture.Client.GetFromJsonAsync<JsonElement>("/api/organization/details");
        Assert.Equal(otherSchool, details.GetProperty("id").GetGuid());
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
        var (manager, organizationId) = await fixture.AddManagerAsync();
        var student = await fixture.AddStudentAsync(organizationId, "Sam");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/organization/directory")).StatusCode);
        fixture.SignIn(manager);
        var courseId = await fixture.AddCourseAsync("Class A");
        var teacher = await fixture.InviteTeacherAsync(manager);
        fixture.SignIn(teacher);
        var classroom = await fixture.AddClassAsync(courseId, ApiTestHost.Today, ApiTestHost.Today.AddDays(7));
        await fixture.ApproveEnrollmentAsync(teacher, student, classroom);
        fixture.SignIn(manager);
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
