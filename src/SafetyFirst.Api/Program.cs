using SafetyFirst.Api.Common.Email;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Health;
using SafetyFirst.Api.Features.Identity;
using Scalar.AspNetCore;

var printPostgresVersion = args is ["--postgres-version"];
NeonConnection.LoadLocalEnvironment();
var builder = WebApplication.CreateBuilder(printPostgresVersion ? [] : args);

if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("DefaultConnection")))
{
    builder.Configuration["ConnectionStrings:DefaultConnection"] = NeonConnection.Read("DATABASE_URL");
}

var app = BuildApplication(builder);

if (printPostgresVersion)
{
    await using var host = app;
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<SafetyFirstDbContext>();
    var version = await db.Database.SqlQueryRaw<string>("SELECT version() AS \"Value\"").SingleAsync();
    Console.WriteLine($"Postgres version: {version}");
    return;
}

app.Run();

public partial class Program
{
    public static WebApplication BuildApplication(WebApplicationBuilder builder)
    {
        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
        builder.Services.AddDbContext<SafetyFirstDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddSingleton<IPostgresReadinessProbe, PostgresReadinessProbe>();
        var webOrigin = builder.Configuration["WebOrigin"];
        if (!string.IsNullOrWhiteSpace(webOrigin))
        {
            builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
                policy.WithOrigins(webOrigin).AllowAnyHeader().WithMethods("GET", "POST", "PATCH", "PUT")
                    .WithExposedHeaders("Retry-After")));
        }
        builder.Services.AddNeonAuthentication(builder.Configuration);
        builder.Services.AddApiRateLimiting(builder.Configuration);
        builder.Services.AddHttpClient();
        builder.Services.AddScoped<IEmailService, ResendEmailService>();
        builder.Services.AddControllers();
        builder.Services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                // Resolve operations against the document's origin, including behind TLS termination.
                document.Servers = [new() { Url = "/" }];
                return Task.CompletedTask;
            });
            options.AddOperationTransformer((operation, context, _) =>
            {
                if (context.Description.RelativePath?.StartsWith("api/", StringComparison.OrdinalIgnoreCase) == true)
                {
                    operation.Responses ??= new();
                    operation.Responses.TryAdd("429", new Microsoft.OpenApi.OpenApiResponse
                    {
                        Description = "Too many requests. Retry-After specifies how many seconds to wait."
                    });
                }
                return Task.CompletedTask;
            });
        });

        var app = builder.Build();
        if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("ApiDocs:Enabled"))
        {
            app.MapOpenApi();
            app.MapScalarApiReference();
        }

        app.UseHttpsRedirection();
        if (!string.IsNullOrWhiteSpace(webOrigin)) app.UseCors();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.MapControllers();
        return app;
    }
}
