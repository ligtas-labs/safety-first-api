using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;

namespace SafetyFirst.Api.Tests;

public sealed class OpenApiContractTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Documents_same_origin_and_all_controller_responses(string environment)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            EnvironmentName = environment
        });
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ApiDocs:Enabled"] = "true" });
        builder.WebHost.UseTestServer();
        await using var app = Program.BuildApplication(builder);
        await app.StartAsync();
        using var client = app.GetTestClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        Assert.Equal("/", document.RootElement.GetProperty("servers")[0].GetProperty("url").GetString());

        var paths = document.RootElement.GetProperty("paths");
        AssertResponses("/health/ready", "get", "200", "503");
        AssertResponses("/api/account", "get", "200", "401", "403");
        AssertResponses("/api/account", "patch", "200", "400", "401", "403", "415");
        AssertResponses("/api/account/organizations", "get", "200", "401", "403");
        AssertResponses("/api/account/student", "post", "200", "400", "401", "403", "409", "415");
        AssertResponses("/api/courses/catalog", "get", "200", "400", "401", "403");
        AssertResponses("/api/courses/{courseId}", "patch", "204", "400", "401", "403", "404", "409", "415");
        AssertResponses("/api/courses/{courseId}/unpublish", "post", "204", "401", "403", "404", "409");
        AssertResponses("/api/courses/{courseId}/publish", "post", "204", "401", "403", "404");
        AssertResponses("/api/classes", "get", "200", "401", "403");
        AssertResponses("/api/classes", "post", "200", "400", "401", "403", "409", "415");
        AssertResponses("/api/classes/{classId}/join-code", "post", "200", "401", "403", "404");
        AssertResponses("/api/classes/join", "post", "200", "400", "401", "403", "415");
        AssertResponses("/api/classes/{classId}/enrollments/{enrollmentId}/approve", "post", "204", "401", "403", "404", "409");
        AssertResponses("/api/classes/{classId}/enrollments/{enrollmentId}/deny", "post", "204", "401", "403", "404", "409");
        AssertResponses("/api/classes/{classId}/enrollments/{enrollmentId}/revoke", "post", "204", "401", "403", "404", "409");
        AssertResponses("/api/organization", "post", "200", "400", "401", "403", "409", "415");
        AssertResponses("/api/organization", "patch", "204", "400", "401", "403", "415");
        AssertResponses("/api/organization/directory", "get", "200", "401", "403");
        AssertResponses("/api/organization/invitations", "post", "202", "400", "401", "403", "415", "503");
        AssertResponses("/api/organization/invitations/accept", "post", "204", "400", "401", "403", "409", "415");

        void AssertResponses(string path, string method, params string[] expected)
        {
            var responses = paths.GetProperty(path).GetProperty(method).GetProperty("responses");
            var statuses = path.StartsWith("/api/", StringComparison.Ordinal) ? expected.Append("429") : expected;
            Assert.Equal(statuses.Order(), responses.EnumerateObject().Select(response => response.Name).Order());
        }
    }
}
