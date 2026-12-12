using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace SafetyFirst.Api;

internal static class ApiRateLimiting
{
    public const string ClassJoinPolicy = "class-join";
    public const string TeacherInvitationPolicy = "teacher-invitation";
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    public static void AddApiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var requests = ReadLimit(configuration, "RequestsPerMinute", 120);
        var classJoins = ReadLimit(configuration, "ClassJoinsPerMinute", 10);
        var invitations = ReadLimit(configuration, "TeacherInvitationsPerMinute", 5);

        services.AddRateLimiter(options =>
        {
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                context.GetEndpoint() is not null && context.Request.Path.StartsWithSegments("/api")
                    ? PerAccount(context, requests)
                    : RateLimitPartition.GetNoLimiter(string.Empty));
            options.AddPolicy(ClassJoinPolicy, context => PerAccount(context, classJoins));
            options.AddPolicy(TeacherInvitationPolicy, context => PerAccount(context, invitations));
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                var response = context.HttpContext.Response;
                response.Headers.CacheControl = "no-store";
                var delay = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                    ? retryAfter
                    : Window;
                response.Headers.RetryAfter = Math.Max(1, Math.Ceiling(delay.TotalSeconds))
                    .ToString(CultureInfo.InvariantCulture);

                return new ValueTask(Results.Problem(
                    statusCode: StatusCodes.Status429TooManyRequests,
                    title: "Too many requests",
                    detail: "Wait before trying again.").ExecuteAsync(context.HttpContext));
            };
        });
    }

    private static RateLimitPartition<string> PerAccount(HttpContext context, int permits)
    {
        var subject = context.User.Identity?.IsAuthenticated == true
            ? context.User.FindFirst("sub")?.Value
            : null;
        if (string.IsNullOrWhiteSpace(subject))
            return RateLimitPartition.GetNoLimiter(string.Empty);

        return RateLimitPartition.GetSlidingWindowLimiter(subject, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = Window,
            SegmentsPerWindow = 6,
            QueueLimit = 0,
            AutoReplenishment = true
        });
    }

    private static int ReadLimit(IConfiguration configuration, string name, int fallback)
    {
        var key = $"RateLimiting:{name}";
        var value = configuration.GetValue(key, fallback);
        return value > 0 ? value : throw new InvalidOperationException($"{key} must be positive.");
    }
}
