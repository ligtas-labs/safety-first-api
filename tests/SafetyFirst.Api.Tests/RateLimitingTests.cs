using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace SafetyFirst.Api.Tests;

public sealed class RateLimitingTests
{
    [Theory]
    [InlineData("/api/classes/join", "ClassJoinsPerMinute")]
    [InlineData("/api/organization/invitations", "TeacherInvitationsPerMinute")]
    public async Task LimitsArePerAccountAndReturnBrowserReadableRetryAfter(string path, string limit)
    {
        const string origin = "https://web.example.test";
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            EnvironmentName = "Testing"
        });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["WebOrigin"] = origin,
            ["RateLimiting:RequestsPerMinute"] = "3",
            [$"RateLimiting:{limit}"] = "1"
        });
        builder.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestAuthentication>(
            "Test", _ => { });
        builder.Services.PostConfigure<AuthenticationOptions>(options => options.DefaultScheme = "Test");

        await using var app = Program.BuildApplication(builder);
        await app.StartAsync();
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://localhost");
        client.DefaultRequestHeaders.Add("Origin", origin);

        using var unauthorized = await client.PostAsJsonAsync(path, new { });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        client.DefaultRequestHeaders.Add("X-Test-Subject", "student-a");
        using var invalidJson = new StringContent("{", System.Text.Encoding.UTF8, "application/json");
        using var otherWrite = await client.PostAsync("/api/classes", invalidJson);
        Assert.Equal(HttpStatusCode.BadRequest, otherWrite.StatusCode);

        using var first = await client.PostAsJsonAsync(path, new { });
        Assert.Equal(HttpStatusCode.BadRequest, first.StatusCode);
        using var limited = await client.PostAsJsonAsync(path, new { });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        Assert.Contains("Retry-After", limited.Headers.GetValues("Access-Control-Expose-Headers").Single());
        Assert.Equal(429, (await limited.Content.ReadFromJsonAsync<ProblemDetails>())?.Status);

        using var limitedWrite = await client.PostAsJsonAsync("/api/classes", new { });
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedWrite.StatusCode);

        using var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);

        client.DefaultRequestHeaders.Remove("X-Test-Subject");
        client.DefaultRequestHeaders.Add("X-Test-Subject", "student-b");
        using var secondAccount = await client.PostAsJsonAsync(path, new { });
        Assert.Equal(HttpStatusCode.BadRequest, secondAccount.StatusCode);
    }

    private sealed class TestAuthentication(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Subject", out var subject))
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new ClaimsIdentity([new Claim("sub", subject.ToString())], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
