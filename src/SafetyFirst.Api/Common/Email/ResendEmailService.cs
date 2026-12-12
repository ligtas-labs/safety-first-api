using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Text.RegularExpressions;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Common.Email;

internal sealed class ResendEmailService(IConfiguration config, IHttpClientFactory http, ILogger<ResendEmailService> logger) : IEmailService
{
    private static readonly ConcurrentDictionary<string, string> Html = new();
    public bool HasSender => MailAddress.TryCreate(config["RESEND_FROM_EMAIL"], out _);
    public bool IsConfigured => HasSender && !string.IsNullOrWhiteSpace(config["RESEND_API_KEY"]);

    public static bool IsRecipientAddress(string? address) =>
        address is { Length: > 0 and <= FieldLengths.Email }
        && MailAddress.TryCreate(address, out var mailbox)
        && mailbox.Address == address && mailbox.Host.Contains('.');

    private static string Render(EmailMessage message)
    {
        var source = Html.GetOrAdd(message.Template, name =>
        {
            using var stream = typeof(ResendEmailService).Assembly.GetManifestResourceStream($"Email.{name}.html")!;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        });
        return Regex.Replace(source, @"[{]{3}([A-Z_]+)[}]{3}", match =>
            WebUtility.HtmlEncode(message.Variables[match.Groups[1].Value]));
    }

    public async Task<bool> SendAsync(string recipient, EmailMessage message, string idempotencyKey, CancellationToken ct)
    {
        if (!IsConfigured || !IsRecipientAddress(recipient))
        {
            logger.LogWarning("Missing sender configuration or invalid recipient for {Template}", message.Template);
            return false;
        }
        var name = message.Template == "account-invitation" ? "INVITATION" : message.Template.Replace('-', '_').ToUpperInvariant();
        var id = config[$"RESEND_{name}_TEMPLATE_ID"]?.Trim();
        var from = config["RESEND_FROM_EMAIL"];
        var to = new[] { recipient };
        var subject = message.Subject;
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config["RESEND_API_KEY"]);
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        request.Content = string.IsNullOrEmpty(id)
            ? JsonContent.Create(new { from, to, subject, html = Render(message) })
            : JsonContent.Create(new
            {
                from,
                to,
                subject,
                template = new
                {
                    id,
                    variables = message.Variables.ToDictionary(pair => pair.Key, pair =>
                        pair.Key == "ORGANIZATION_NAME" ? WebUtility.HtmlEncode(pair.Value) : pair.Value)
                }
            });
        try
        {
            using var client = http.CreateClient();
            using var response = await client.SendAsync(request, ct);
            if (response.IsSuccessStatusCode) return true;
            logger.LogWarning("Resend rejected {Template} with {Status}", message.Template, response.StatusCode);
        }
        catch (HttpRequestException) { logger.LogWarning("Delivery failed for {Template}", message.Template); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Delivery timed out for {Template}", message.Template);
        }
        return false;
    }
}
