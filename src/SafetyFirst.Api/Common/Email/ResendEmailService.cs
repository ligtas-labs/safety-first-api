using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Common.Email;

internal sealed class ResendEmailService(IConfiguration config, IHttpClientFactory http, ILogger<ResendEmailService> logger) : IEmailService
{
    public bool HasSender => MailAddress.TryCreate(config["RESEND_FROM_EMAIL"], out _);
    public bool IsConfigured => HasSender && !string.IsNullOrWhiteSpace(config["RESEND_API_KEY"]);

    public static bool IsRecipientAddress(string? address) =>
        address is { Length: > 0 and <= FieldLengths.Email }
        && MailAddress.TryCreate(address, out var mailbox)
        && mailbox.Address == address && mailbox.Host.Contains('.');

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
        if (string.IsNullOrWhiteSpace(id)) id = message.Template;
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config["RESEND_API_KEY"]);
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        request.Content = JsonContent.Create(new
        {
            from,
            to,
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
