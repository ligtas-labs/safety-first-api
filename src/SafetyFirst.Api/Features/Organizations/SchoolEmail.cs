using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mail;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Organizations;

internal static class SchoolEmail
{
    private const string LogoContentId = "safety-first-logo";
    private static readonly Lazy<string> LogoContent = new(() =>
    {
        using var stream = typeof(SchoolEmail).Assembly.GetManifestResourceStream("SafetyFirst.EmailLogo")!;
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Convert.ToBase64String(buffer.ToArray());
    });

    public static bool IsRecipientAddress(string? address) =>
        address is { Length: > 0 and <= FieldLengths.Email }
        && MailAddress.TryCreate(address, out var mailbox)
        && mailbox.Address == address && mailbox.Host.Contains('.');

    public static object InlineLogo => new
    {
        filename = "safety-first.png",
        content = LogoContent.Value,
        content_type = "image/png",
        content_id = LogoContentId
    };

    public static string InlineHeader() => Header($"cid:{LogoContentId}");

    public static string Header(Uri origin) => Header(new Uri(origin, "/safety-first-icon.png").AbsoluteUri);

    private static string Header(string imageUrl) =>
        $"""<div style="background:#171d27;color:#ffcf38;padding:20px;font:bold 18px Arial"><img src="{WebUtility.HtmlEncode(imageUrl)}" alt="" width="36" height="36" style="vertical-align:middle;margin-right:10px">Safety First</div>""";

    public static async Task NotifyRequest(
        IHttpClientFactory http, IConfiguration config, string[] recipients, Guid organizationId,
        Guid userId, ILogger logger, CancellationToken ct)
    {
        if (recipients.Length == 0) return;
        var key = config["RESEND_API_KEY"];
        var from = config["RESEND_FROM_EMAIL"];
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(from)
            || !Uri.TryCreate(config["WebOrigin"], UriKind.Absolute, out var origin) || origin.Scheme != "https")
        {
            logger.LogWarning("Teacher request notification is unavailable because email configuration is missing.");
            return;
        }

        using var client = http.CreateClient();
        var url = new Uri(origin, "/organization/settings");
        foreach (var recipient in recipients)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            request.Headers.Add("Idempotency-Key", $"teacher-request/{organizationId}/{userId}/{Array.IndexOf(recipients, recipient)}");
            request.Content = JsonContent.Create(new
            {
                from,
                to = new[] { recipient },
                subject = "Safety First teacher access request",
                text = $"A teacher requested access to your school. Review the request at {url}.",
                html = $"""{Header(origin)}<p>A teacher requested access to your school.</p><p><a href="{WebUtility.HtmlEncode(url.AbsoluteUri)}">Review teacher requests</a></p>"""
            });
            try
            {
                using var response = await client.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode)
                    logger.LogWarning("Teacher request notification failed with status {Status}.", response.StatusCode);
            }
            catch (HttpRequestException) { logger.LogWarning("Teacher request notification delivery failed."); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Teacher request notification delivery timed out.");
            }
        }
    }
}
