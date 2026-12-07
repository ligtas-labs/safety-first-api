using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Organizations;
using ScottBrady.IdentityModel.Tokens;
using Xunit;

namespace SafetyFirst.Api.Tests;

public sealed class AccountEndpointTests
{
    [LocalPostgresFact]
    public async Task Verified_student_provisions_once_and_can_update_only_their_display_name()
    {
        var port = ushort.Parse(Environment.GetEnvironmentVariable(LocalPostgresFactAttribute.PortVariable)!);
        const string issuer = "https://auth.example.test";
        var connection = $"Host=127.0.0.1;Port={port};Database=safetyfirst_test;Username=safetyfirst_test;Password=safetyfirst_test";
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(Program).Assembly.GetName().Name, EnvironmentName = "Testing"
        });
        builder.Configuration.Sources.Clear();
        var subject = Guid.NewGuid().ToString();
        var delivery = new TestMailHandler();
        var userInfo = new TestUserInfoHandler(subject);
        builder.Services.AddHttpClient("neon-userinfo")
            .ConfigurePrimaryHttpMessageHandler(() => userInfo);
        builder.Services.AddHttpClient("").ConfigurePrimaryHttpMessageHandler(() => delivery);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AndroidOAuth:Resource"] = "https://api.example.test", ["AndroidOAuth:ClientId"] = "mobile-fixture",
            ["RESEND_API_KEY"] = "fixture", ["RESEND_FROM_EMAIL"] = "school@example.test", ["WebOrigin"] = "https://web.example.test",
            ["ConnectionStrings:DefaultConnection"] = connection, ["NEON_AUTH_BASE_URL"] = issuer + "/test/auth"
        });
        builder.WebHost.UseTestServer();
        var signingKey = new EdDsaSecurityKey(EdDsa.Create("Ed25519")) { KeyId = "fixture" };
        var metadata = new OpenIdConnectConfiguration { Issuer = issuer };
        metadata.SigningKeys.Add(signingKey);
        builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata));
        await using var app = Program.BuildApplication(builder);
        await app.StartAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
        await db.Database.MigrateAsync();
        var org = new Organization { Name = "Test school", Description = "Synthetic" };
        db.Add(org);
        await db.SaveChangesAsync();
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://localhost");
        string Token(bool verified, string audience = issuer, string tokenIssuer = issuer,
            DateTime? expiry = null, string? email = null) => new JsonWebTokenHandler().CreateToken(
            new SecurityTokenDescriptor { Issuer = tokenIssuer, Audience = audience,
                NotBefore = DateTime.UtcNow.AddMinutes(-5), Expires = expiry ?? DateTime.UtcNow.AddMinutes(2),
                Claims = new Dictionary<string, object> { ["sub"] = subject, ["emailVerified"] = verified,
                    ["email"] = email ?? subject + "@example.test" }, SigningCredentials = new SigningCredentials(signingKey, "EdDSA") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/account")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PatchAsJsonAsync("/api/account", new { displayName = "Anonymous" })).StatusCode);
        foreach (var invalid in new[] { "malformed", Token(true, tokenIssuer: "https://other-auth.example.test"),
            Token(true, expiry: DateTime.UtcNow.AddMinutes(-1)) })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", invalid);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/account")).StatusCode);
        }
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true, "wrong"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/account")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(false));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/account")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        var unprovisioned = await client.GetFromJsonAsync<JsonElement>("/api/account");
        Assert.Equal("needsOnboarding", unprovisioned.GetProperty("status").GetString());
        Assert.False(unprovisioned.TryGetProperty("id", out _));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/account/student",
            new { organizationId = org.Id, displayName = "Learner", role = "teacher" })).StatusCode);
        var body = new { organizationId = org.Id, displayName = "Learner" };
        var attempts = await Task.WhenAll(client.PostAsJsonAsync("/api/account/student", body),
            client.PostAsJsonAsync("/api/account/student", body));
        Assert.All(attempts, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        string MobileToken(string clientId) => new JsonWebTokenHandler().CreateToken(
            new SecurityTokenDescriptor { Issuer = issuer + "/test/auth", Audience = "https://api.example.test",
                Expires = DateTime.UtcNow.AddMinutes(2), Claims = new Dictionary<string, object>
                { ["sub"] = subject, ["client_id"] = clientId }, SigningCredentials = new SigningCredentials(signingKey, "EdDSA") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", MobileToken("wrong-client"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/account")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", MobileToken("mobile-fixture"));
        var mobileProfile = await client.GetFromJsonAsync<JsonElement>("/api/account");
        userInfo.Available = false;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/account")).StatusCode);
        userInfo.Available = true;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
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
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true, email: learner + "@example.test"));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/account/student", body)).StatusCode);
        var collision = await client.GetFromJsonAsync<JsonElement>("/api/account");
        Assert.Equal("needsOnboarding", collision.GetProperty("status").GetString());
        subject = Guid.NewGuid().ToString();
        db.Add(new SafetyFirst.Api.Features.Identity.UserAccount { Email = subject + "@example.test",
            DisplayName = "Teacher", Role = "teacher", NeonAuthSubject = subject });
        await db.SaveChangesAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        var teacherProfile = await client.GetFromJsonAsync<JsonElement>("/api/account");
        Assert.Equal("teacher", teacherProfile.GetProperty("role").GetString());
        Assert.NotEqual(learnerId, teacherProfile.GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/account/student", body)).StatusCode);
        var created = await client.PostAsJsonAsync("/api/organization", new { name = "Campus", description = "Lab" });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes",
            new { name = "Unlinked class", term = "1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/courses",
            new { title = "   " })).StatusCode);
        var initialCourse = await client.PostAsJsonAsync("/api/courses", new { title = "Class A" });
        Assert.Equal(HttpStatusCode.OK, initialCourse.StatusCode);
        var initialCourseId = (await initialCourse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes", new { courseId = initialCourseId })).StatusCode);
        var classResponse = await client.PostAsJsonAsync("/api/classes", new { courseId = initialCourseId, startsOn = today, endsOn = today.AddDays(7) });
        Assert.Equal(HttpStatusCode.OK, classResponse.StatusCode);
        var classroom = await classResponse.Content.ReadFromJsonAsync<JsonElement>();
        var code = classroom.GetProperty("joinCode").GetString();
        var teacher = subject;
        subject = learner;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes/join", new { code })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/organization/directory")).StatusCode);
        subject = Guid.NewGuid().ToString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        var campus = await created.Content.ReadFromJsonAsync<JsonElement>();
        var approvedStudent = subject;
        var secondRegistration = await client.PostAsJsonAsync("/api/account/student",
            new { organizationId = campus.GetProperty("id").GetGuid(), displayName = "Sam" });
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
        subject = teacher;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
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
        subject = learnerInCampus;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/account/student",
            new { organizationId = campus.GetProperty("id").GetGuid(), displayName = "New learner" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/classes/{classId}/join-code", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/classes/join", new { code = newCode })).StatusCode);
        var studentClasses = await client.GetFromJsonAsync<JsonElement>("/api/classes");
        Assert.False(studentClasses[0].TryGetProperty("joinCode", out _));
        subject = teacher;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        var directory = await client.GetFromJsonAsync<JsonElement>("/api/organization/directory");
        Assert.Equal("Sam", directory.GetProperty("classes")[0].GetProperty("roster")[0].GetProperty("displayName").GetString());
        var invitedSubject = Guid.NewGuid().ToString();
        var invitedEmail = invitedSubject + "@example.test";
        db.Add(new SafetyFirst.Api.Features.Identity.UserAccount { Email = invitedEmail,
            DisplayName = "Invited teacher", Role = "teacher", NeonAuthSubject = invitedSubject });
        await db.SaveChangesAsync();
        var invitation = await client.PostAsJsonAsync("/api/organization/invitations", new { email = invitedEmail });
        Assert.Equal(HttpStatusCode.Accepted, invitation.StatusCode);
        Assert.Equal(invitedEmail, delivery.Recipient);
        var accept = new { token = delivery.Code };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/organization/invitations/accept", accept)).StatusCode);
        subject = invitedSubject;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/organization/invitations/accept", accept)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/organization/directory")).StatusCode);
        subject = teacher;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        var expired = new { courseId = initialCourseId, startsOn = today.AddDays(-7), endsOn = today.AddDays(-1) };
        var expiredResponse = await client.PostAsJsonAsync("/api/classes", expired);
        Assert.Equal(HttpStatusCode.OK, expiredResponse.StatusCode);
        var expiredClass = await expiredResponse.Content.ReadFromJsonAsync<JsonElement>();
        var expiredId = expiredClass.GetProperty("id").GetGuid();
        var expiredCode = expiredClass.GetProperty("joinCode").GetString();
        var active = await client.GetFromJsonAsync<JsonElement>("/api/classes");
        Assert.DoesNotContain(active.EnumerateArray(), c => c.GetProperty("id").GetGuid() == expiredId);
        Assert.True(await db.Set<SafetyFirst.Api.Features.Classes.Classroom>().AnyAsync(c => c.Id == expiredId));
        subject = learnerInCampus;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes/join", new { code = expiredCode })).StatusCode);
        Assert.Equal("Teacher", studentClasses[0].GetProperty("teacherName").GetString());
        subject = invitedSubject;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));

        var classPath = $"/api/classes/{classId}";
        var changes = new { startsOn = today, endsOn = today.AddDays(30), stubCode = "749" };
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync(classPath, changes)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(classPath + "/archive", null)).StatusCode);

        subject = teacher;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync(classPath, new { startsOn = today })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PatchAsJsonAsync(classPath, changes)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PatchAsJsonAsync(classPath, new { stubCode = "750" })).StatusCode);
        var editedClass = (await client.GetFromJsonAsync<JsonElement>("/api/classes"))[0];
        Assert.Equal(changes.startsOn, editedClass.GetProperty("startsOn").Deserialize<DateOnly>());
        Assert.Equal(changes.endsOn, editedClass.GetProperty("endsOn").Deserialize<DateOnly>());
        Assert.Equal("750", editedClass.GetProperty("stubCode").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync(classPath + "/archive", null)).StatusCode);
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/classes")).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync(classPath, changes)).StatusCode);
        Assert.True(await db.Set<SafetyFirst.Api.Features.Classes.Enrollment>().AnyAsync(e => e.Id == request && e.Status == "approved"));
        subject = learnerInCampus;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes/join", new { code })).StatusCode);

        subject = teacher;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        var archivedList = await client.GetFromJsonAsync<JsonElement>("/api/classes?archived=true");
        var archivedClass = Assert.Single(archivedList.EnumerateArray(), row => row.GetProperty("id").GetGuid() == classId);
        Assert.True(archivedClass.GetProperty("archived").GetBoolean());
        Assert.False(archivedClass.TryGetProperty("joinCode", out _));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/classes/{expiredId}/republish", new { })).StatusCode);
        subject = learnerInCampus;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/classes?archived=true")).GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(classPath + "/republish", new { })).StatusCode);
        subject = approvedStudent;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        var studentArchive = await client.GetFromJsonAsync<JsonElement>("/api/classes?archived=true");
        Assert.Equal(classId, Assert.Single(studentArchive.EnumerateArray()).GetProperty("id").GetGuid());
        subject = teacher;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(classPath + "/republish", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync($"/api/classes/{expiredId}/republish",
            new { endsOn = today.AddDays(30) })).StatusCode);
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/classes?archived=true")).GetArrayLength());

        var courseResponse = await client.PostAsJsonAsync("/api/courses", new { title = "Occupational Safety and Health", code = "engg 1030" });
        Assert.Equal(HttpStatusCode.OK, courseResponse.StatusCode);
        var courseId = (await courseResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/courses",
            new { title = "Duplicate", code = " ENGG 1030 " })).StatusCode);
        var coursePath = $"/api/courses/{courseId}";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync(coursePath, new { title = "   " })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync($"/api/courses/{Guid.NewGuid()}",
            new { title = "Missing" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PatchAsJsonAsync($"/api/courses/{initialCourseId}",
            new { title = "Duplicate", code = " engg 1030 " })).StatusCode);
        var firstOffering = await client.PostAsJsonAsync("/api/classes",
            new { courseId, stubCode = "749", startsOn = today, endsOn = today.AddDays(30) });
        var secondOffering = await client.PostAsJsonAsync("/api/classes",
            new { courseId, stubCode = "750", startsOn = today, endsOn = today.AddDays(30) });
        Assert.Equal(HttpStatusCode.OK, firstOffering.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondOffering.StatusCode);
        var firstOfferingResult = await firstOffering.Content.ReadFromJsonAsync<JsonElement>();
        var secondOfferingResult = await secondOffering.Content.ReadFromJsonAsync<JsonElement>();
        var offeringCode = firstOfferingResult.GetProperty("joinCode").GetString();
        Assert.Matches($"^CAM-{today.Year}-[A-Z2-9]{{8}}$", offeringCode!);
        Assert.NotEqual(offeringCode, secondOfferingResult.GetProperty("joinCode").GetString());
        var offeringId = firstOfferingResult.GetProperty("id").GetGuid();
        var rotation = await client.PostAsync($"/api/classes/{offeringId}/join-code?replace=true", null);
        Assert.Equal(HttpStatusCode.OK, rotation.StatusCode);
        var rotatedCode = (await rotation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("joinCode").GetString();
        Assert.NotEqual(offeringCode, rotatedCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PatchAsJsonAsync(coursePath,
            new { title = " Construction Safety ", code = " engg 1030 " })).StatusCode);
        var firstPage = await client.GetFromJsonAsync<JsonElement>("/api/courses/catalog?offset=0&limit=1");
        var secondPage = await client.GetFromJsonAsync<JsonElement>("/api/courses/catalog?offset=1&limit=1");
        Assert.Equal(2, firstPage.GetProperty("total").GetInt32());
        Assert.Equal(initialCourseId, Assert.Single(firstPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        var pagedCourse = Assert.Single(secondPage.GetProperty("items").EnumerateArray());
        Assert.Equal(courseId, pagedCourse.GetProperty("id").GetGuid());
        Assert.Equal(2, pagedCourse.GetProperty("activeClassCount").GetInt32());
        var filteredPage = await client.GetFromJsonAsync<JsonElement>("/api/courses/catalog?search=engg&activity=with-classes");
        Assert.Equal(1, filteredPage.GetProperty("total").GetInt32());
        Assert.Equal(courseId, Assert.Single(filteredPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        var noActiveClasses = await client.GetFromJsonAsync<JsonElement>("/api/courses/catalog?activity=without-classes");
        Assert.Equal(0, noActiveClasses.GetProperty("total").GetInt32());
        var sortedPage = await client.GetFromJsonAsync<JsonElement>("/api/courses/catalog?sort=title&direction=desc&limit=1");
        Assert.Equal(courseId, Assert.Single(sortedPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/courses/catalog?sort=unknown")).StatusCode);
        var pastEnd = await client.GetFromJsonAsync<JsonElement>("/api/courses/catalog?offset=20&limit=1");
        Assert.Empty(pastEnd.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/courses/catalog?offset=-1")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/courses/catalog?limit=51")).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync(coursePath + "/unpublish", null)).StatusCode);

        subject = invitedSubject;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PatchAsJsonAsync(coursePath,
            new { title = "Cannot edit shared catalog" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(coursePath + "/unpublish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(coursePath + "/publish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/courses/catalog?unpublished=true")).StatusCode);

        subject = learnerInCampus;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/courses")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/courses/catalog")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes/join", new { code = offeringCode })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/classes/join",
            new { code = $" {rotatedCode!.ToLowerInvariant()} " })).StatusCode);
        var joined = await client.GetFromJsonAsync<JsonElement>("/api/classes");
        var offering = Assert.Single(joined.EnumerateArray(), row => row.GetProperty("id").GetGuid() == offeringId);
        Assert.Equal("ENGG 1030", offering.GetProperty("courseCode").GetString());
        Assert.Equal("749", offering.GetProperty("stubCode").GetString());
        Assert.Equal("Construction Safety", offering.GetProperty("name").GetString());

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/classes/{classId}/enrollments/{request}/revoke", null)).StatusCode);
        subject = teacher;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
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
        subject = approvedStudent;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/classes?enrolledOnly=true")).EnumerateArray());
        Assert.Equal("revoked", (await client.GetFromJsonAsync<JsonElement>("/api/classes"))[0].GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes/join", new { code = newCode })).StatusCode);
        var revokedRetry = await client.PostAsJsonAsync("/api/classes/join", new { code = currentClassCode });
        Assert.Equal(HttpStatusCode.OK, revokedRetry.StatusCode);
        Assert.Equal("pending", (await revokedRetry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/classes?enrolledOnly=true")).EnumerateArray());
        subject = teacher;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        var reopenedClass = (await client.GetFromJsonAsync<JsonElement>("/api/classes")).EnumerateArray()
            .Single(row => row.GetProperty("id").GetGuid() == classId);
        Assert.Empty(reopenedClass.GetProperty("roster").EnumerateArray());
        Assert.Single(reopenedClass.GetProperty("requests").EnumerateArray(), row => row.GetProperty("id").GetGuid() == request);
        subject = learnerInCampus;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        var expiredJoin = await client.PostAsJsonAsync("/api/classes/join", new { code = rotatedCode });
        Assert.Equal(HttpStatusCode.BadRequest, expiredJoin.StatusCode);
        Assert.True((await expiredJoin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("Code", out _));
        subject = teacher;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        var renewal = await client.PostAsync($"/api/classes/{offeringId}/join-code", null);
        Assert.Equal(HttpStatusCode.OK, renewal.StatusCode);
        var renewedCode = (await renewal.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("joinCode").GetString();
        Assert.NotEqual(rotatedCode, renewedCode);
        subject = learnerInCampus;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        var retry = await client.PostAsJsonAsync("/api/classes/join", new { code = renewedCode });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal("pending", (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        await db.Set<SafetyFirst.Api.Features.Classes.Classroom>().Where(c => c.Id == offeringId)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.CourseId, (Guid?)null));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes/join", new { code = renewedCode })).StatusCode);
        subject = teacher;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        var legacyPath = $"/api/classes/{offeringId}";
        Assert.DoesNotContain((await client.GetFromJsonAsync<JsonElement>("/api/classes")).EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == offeringId);
        Assert.Contains((await client.GetFromJsonAsync<JsonElement>("/api/classes?archived=true")).EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == offeringId);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync(legacyPath, changes)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(legacyPath + "/republish", new { })).StatusCode);

        var publicationCourse = await client.PostAsJsonAsync("/api/courses", new { title = "Course publication fixture" });
        var publicationId = (await publicationCourse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var publicationPath = $"/api/courses/{publicationId}";
        var historicalClass = await client.PostAsJsonAsync("/api/classes",
            new { courseId = publicationId, startsOn = today.AddDays(-7), endsOn = today.AddDays(-1) });
        Assert.Equal(HttpStatusCode.OK, historicalClass.StatusCode);
        var historicalClassId = (await historicalClass.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync(publicationPath + "/unpublish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync(publicationPath + "/unpublish", null)).StatusCode);
        Assert.DoesNotContain((await client.GetFromJsonAsync<JsonElement>("/api/courses")).EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == publicationId);
        var unpublished = await client.GetFromJsonAsync<JsonElement>("/api/courses/catalog?unpublished=true");
        Assert.Equal(publicationId, Assert.Single(unpublished.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/classes",
            new { courseId = publicationId, startsOn = today, endsOn = today })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/classes/{historicalClassId}/republish",
            new { endsOn = today })).StatusCode);
        Assert.Contains((await client.GetFromJsonAsync<JsonElement>("/api/classes?archived=true")).EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == historicalClassId && row.GetProperty("courseId").GetGuid() == publicationId);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync(publicationPath + "/publish", null)).StatusCode);
        Assert.Contains((await client.GetFromJsonAsync<JsonElement>("/api/courses")).EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == publicationId);

        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/account")).StatusCode);
        subject = learner;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(true));
        var restoredProfile = await client.GetFromJsonAsync<JsonElement>("/api/account");
        Assert.Equal(learnerId, restoredProfile.GetProperty("id").GetGuid());
        Assert.Equal("Changed", restoredProfile.GetProperty("displayName").GetString());
    }

    private sealed class TestUserInfoHandler(string subject) : HttpMessageHandler
    {
        public bool Available { get; set; } = true;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://auth.example.test/test/auth/oauth2/userinfo", request.RequestUri!.ToString());
            if (!Available)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = JsonContent.Create(new { sub = subject, email = subject + "@example.test", email_verified = true })
            });
        }
    }
    private sealed class TestMailHandler : HttpMessageHandler
    {
        public string? Code { get; private set; }
        public string? Recipient { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://api.resend.com/emails", request.RequestUri!.ToString());
            Assert.Equal("fixture", request.Headers.Authorization!.Parameter);
            var message = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Recipient = message.GetProperty("to")[0].GetString();
            Code = message.GetProperty("text").GetString()!.Split("#token=")[1];
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
