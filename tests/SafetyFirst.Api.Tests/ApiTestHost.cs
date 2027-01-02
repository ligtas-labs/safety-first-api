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

internal sealed class ApiTestHost(
    WebApplication app,
    HttpClient client,
    EdDsaSecurityKey signingKey,
    string subject,
    ApiTestHost.TestMailHandler delivery,
    ApiTestHost.TestUserInfoHandler userInfo) : IAsyncDisposable
{
    public const string CollectionName = "PostgreSQL endpoints";
    public const string Issuer = "https://auth.example.test";
    public HttpClient Client { get; } = client;
    public string Subject { get; } = subject;
    public TestMailHandler Delivery { get; } = delivery;
    public TestUserInfoHandler UserInfo { get; } = userInfo;
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));

    public static async Task<ApiTestHost> StartAsync(string webOrigin = "https://web.example.test", string environment = "Testing", string fromEmail = "school@example.test", string? invitationTemplateId = null, string? resetTemplateId = null)
    {
        var port = ushort.Parse(Environment.GetEnvironmentVariable(LocalPostgresFactAttribute.PortVariable)!);
        var connection = $"Host=127.0.0.1;Port={port};Database=safetyfirst_test;Username=safetyfirst_test;Password=safetyfirst_test;Options=-c safetyfirst.synthetic_hot_work=on";
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            EnvironmentName = environment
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
            ["AndroidOAuth:Resource"] = "https://api.example.test",
            ["AndroidOAuth:ClientId"] = "mobile-fixture",
            ["RESEND_API_KEY"] = "fixture",
            ["RESEND_FROM_EMAIL"] = fromEmail,
            ["WebOrigin"] = webOrigin,
            ["RESEND_INVITATION_TEMPLATE_ID"] = invitationTemplateId,
            ["RESEND_PASSWORD_RESET_TEMPLATE_ID"] = resetTemplateId,
            ["PlatformAdministration:SuperadminSubjects:0"] = "platform-admin-fixture",
            ["ConnectionStrings:DefaultConnection"] = connection,
            ["NEON_AUTH_BASE_URL"] = Issuer + "/test/auth"
        });
        builder.WebHost.UseTestServer();
        var signingKey = new EdDsaSecurityKey(EdDsa.Create("Ed25519")) { KeyId = "fixture" };
        var metadata = new OpenIdConnectConfiguration { Issuer = Issuer };
        metadata.SigningKeys.Add(signingKey);
        builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata));
        var app = Program.BuildApplication(builder);
        try
        {
            await app.StartAsync();
            await using var scope = app.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>().Database.MigrateAsync();
            var client = app.GetTestClient();
            client.BaseAddress = new Uri("https://localhost");
            return new ApiTestHost(app, client, signingKey, subject, delivery, userInfo);
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    public string Token(string subject, bool verified = true, string audience = Issuer, string tokenIssuer = Issuer,
        DateTime? expiry = null, string? email = null) => new JsonWebTokenHandler().CreateToken(
        new SecurityTokenDescriptor
        {
            Issuer = tokenIssuer,
            Audience = audience,
            NotBefore = DateTime.UtcNow.AddMinutes(-5),
            Expires = expiry ?? DateTime.UtcNow.AddMinutes(2),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = subject,
                ["emailVerified"] = verified,
                ["email"] = email ?? subject + "@example.test"
            },
            SigningCredentials = new SigningCredentials(signingKey, "EdDSA")
        });

    public HttpRequestMessage AuthEmailWebhook(string payload)
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var header = Base64UrlEncoder.Encode("{\"alg\":\"EdDSA\"}");
        var data = Base64UrlEncoder.Encode($"{timestamp}.{Base64UrlEncoder.Encode(payload)}");
        var factory = signingKey.CryptoProviderFactory;
        var signer = factory.CreateForSigning(signingKey, "EdDSA");
        try
        {
            var signed = Base64UrlEncoder.Encode(signer.Sign(System.Text.Encoding.ASCII.GetBytes($"{header}.{data}")));
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/email-webhook")
            {
                Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json")
            };
            request.Headers.Add("Neon-Better-Auth-Timestamp", timestamp);
            request.Headers.Add("Neon-Better-Auth-Signature-Kid", signingKey.KeyId);
            request.Headers.Add("Neon-Better-Auth-Signature", $"{header}..{signed}");
            return request;
        }
        finally { factory.ReleaseSignatureProvider(signer); }
    }

    public string MobileToken(string subject, string clientId) => new JsonWebTokenHandler().CreateToken(
        new SecurityTokenDescriptor
        {
            Issuer = Issuer + "/test/auth",
            Audience = "https://api.example.test",
            Expires = DateTime.UtcNow.AddMinutes(2),
            Claims = new Dictionary<string, object>
            { ["sub"] = subject, ["client_id"] = clientId },
            SigningCredentials = new SigningCredentials(signingKey, "EdDSA")
        });

    public void SignIn(string subject) => Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(subject));

    public async Task<string> AddTeacherAsync(string name = "Teacher")
    {
        var subject = Guid.NewGuid().ToString();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
        db.Add(new SafetyFirst.Api.Features.Identity.UserAccount
        {
            Email = subject + "@example.test",
            DisplayName = name,
            Role = "teacher",
            NeonAuthSubject = subject
        });
        await db.SaveChangesAsync();
        return subject;
    }

    public async Task<Guid> AddOrganizationAsync()
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
        var organization = new Organization { Name = "Test school", Description = "Synthetic" };
        db.Add(organization);
        await db.SaveChangesAsync();
        return organization.Id;
    }

    public async Task<(string Subject, Guid OrganizationId)> AddManagerAsync()
    {
        var manager = await AddTeacherAsync();
        SignIn("platform-admin-fixture");
        var created = await Client.PostAsJsonAsync("/api/organization", new { name = "Campus", description = "Lab" });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var organizationId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
        var user = await db.Set<SafetyFirst.Api.Features.Identity.UserAccount>().SingleAsync(u => u.NeonAuthSubject == manager);
        user.Role = "organization_moderator";
        db.Memberships.Add(new OrganizationMembership { UserId = user.Id, OrganizationId = organizationId, IsManager = true });
        await db.SaveChangesAsync();
        SignIn(manager);
        return (manager, organizationId);
    }

    public async Task<string> AddStudentAsync(Guid organizationId, string name)
    {
        var student = Guid.NewGuid().ToString();
        SignIn(student);
        var response = await Client.PostAsJsonAsync("/api/account/student", new { organizationId, displayName = name });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return student;
    }

    public async Task<string> InviteTeacherAsync(string manager)
    {
        var invited = await AddTeacherAsync("Invited teacher");
        SignIn(manager);
        var invite = await Client.PostAsJsonAsync("/api/organization/invitations", new { email = invited + "@example.test" });
        Assert.Equal(HttpStatusCode.Accepted, invite.StatusCode);
        SignIn(invited);
        var accept = await Client.PostAsJsonAsync("/api/organization/invitations/accept", new { token = Delivery.Code });
        Assert.Equal(HttpStatusCode.NoContent, accept.StatusCode);
        SignIn(manager);
        return invited;
    }

    public async Task<Guid> AddCourseAsync(string title)
    {
        var response = await Client.PostAsJsonAsync("/api/courses", new { title });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    public async Task AssignCourseToSignedInTeacherAsync(Guid courseId)
    {
        var account = await Client.GetFromJsonAsync<JsonElement>("/api/account");
        var teacherId = account.GetProperty("id").GetGuid();
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
        if (!await db.TeacherCourseAssignments.AnyAsync(a => a.TeacherId == teacherId && a.CourseId == courseId))
        {
            db.TeacherCourseAssignments.Add(new SafetyFirst.Api.Features.Courses.TeacherCourseAssignment
            { TeacherId = teacherId, CourseId = courseId });
            await db.SaveChangesAsync();
        }
    }

    public async Task<JsonElement> AddClassAsync(Guid courseId, DateOnly startsOn, DateOnly endsOn, string? stubCode = null)
    {
        await AssignCourseToSignedInTeacherAsync(courseId);
        var response = await Client.PostAsJsonAsync("/api/classes", new { courseId, startsOn, endsOn, stubCode });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public async Task<JsonElement> GetClassAsync(Guid classId)
    {
        var classes = await Client.GetFromJsonAsync<JsonElement>("/api/classes");
        return Assert.Single(classes.EnumerateArray(), row => row.GetProperty("id").GetGuid() == classId);
    }

    public async Task<Guid> ApproveEnrollmentAsync(string teacher, string student, JsonElement classroom)
    {
        SignIn(student);
        var joined = await Client.PostAsJsonAsync("/api/classes/join", new { code = classroom.GetProperty("joinCode").GetString() });
        Assert.Equal(HttpStatusCode.OK, joined.StatusCode);
        SignIn(teacher);
        var classId = classroom.GetProperty("id").GetGuid();
        var roster = await GetClassAsync(classId);
        var request = Assert.Single(roster.GetProperty("requests").EnumerateArray()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await Client.PostAsync($"/api/classes/{classId}/enrollments/{request}/approve", null)).StatusCode);
        return request;
    }

    public AsyncServiceScope CreateScope() => app.Services.CreateAsyncScope();

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await app.DisposeAsync();
    }

    internal sealed class TestUserInfoHandler(string subject) : HttpMessageHandler
    {
        public bool Available { get; set; } = true;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://auth.example.test/test/auth/oauth2/userinfo", request.RequestUri!.ToString());
            if (!Available)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { sub = subject, email = subject + "@example.test", email_verified = true })
            });
        }
    }
    internal sealed class TestMailHandler : HttpMessageHandler
    {
        public string? Code { get; private set; }
        public string? Recipient { get; private set; }
        public string? Alias => Template?.GetProperty("id").GetString();
        public string? Variable(string key) => Template?.GetProperty("variables").GetProperty(key).GetString();
        public string? Html { get; private set; }
        public JsonElement? Logo { get; private set; }
        public JsonElement? Template { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://api.resend.com/emails", request.RequestUri!.ToString());
            Assert.Equal("fixture", request.Headers.Authorization!.Parameter);
            var message = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Assert.False(message.TryGetProperty("subject", out _));
            Assert.False(message.TryGetProperty("html", out _));
            Html = message.TryGetProperty("html", out var html) ? html.GetString() : null;
            Template = message.TryGetProperty("template", out var template) ? template : null;
            Logo = message.TryGetProperty("attachments", out var attachments) ? attachments[0] : null;
            Recipient = message.GetProperty("to")[0].GetString();
            var invitationContent = Template is { } templateData && templateData.GetProperty("variables").TryGetProperty("INVITATION_URL", out var url)
                ? url.GetString() : Html;
            Code = invitationContent?.Split("#token=").ElementAtOrDefault(1)?.Split('"')[0];
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
