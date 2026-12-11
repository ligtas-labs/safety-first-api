using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Identity;

[AllowAnonymous, ApiController, Route("api/auth/email-webhook")]
public sealed class AuthEmailController(IOptionsMonitor<JwtBearerOptions> authentication,
    IConfiguration config, IHttpClientFactory http) : ControllerBase
{
    [HttpPost, RequestSizeLimit(32768)]
    public async Task<IActionResult> Send(CancellationToken ct)
    {
        var timestamp = Request.Headers["Neon-Better-Auth-Timestamp"].ToString();
        var kid = Request.Headers["Neon-Better-Auth-Signature-Kid"].ToString();
        var signature = Request.Headers["Neon-Better-Auth-Signature"].ToString().Split('.');
        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var sentAt)
            || sentAt < DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 300_000
            || sentAt > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 30_000
            || string.IsNullOrWhiteSpace(kid) || signature is not [_, "", _])
            return Unauthorized();

        using var body = new MemoryStream();
        await Request.Body.CopyToAsync(body, ct);
        var payload = body.ToArray();
        var keys = authentication.Get(JwtBearerDefaults.AuthenticationScheme).ConfigurationManager;
        if (keys is null) return StatusCode(503);
        var metadata = await keys.GetConfigurationAsync(ct);
        var key = metadata.SigningKeys.FirstOrDefault(item => item.KeyId == kid);
        if (key is null)
        {
            keys.RequestRefresh();
            return Unauthorized();
        }

        try
        {
            var signed = Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes($"{timestamp}.{Base64UrlEncoder.Encode(payload)}"));
            var factory = key.CryptoProviderFactory;
            var verifier = factory.CreateForVerifying(key, "EdDSA");
            if (verifier is null) return Unauthorized();
            try
            {
                if (!verifier.Verify(Encoding.ASCII.GetBytes($"{signature[0]}.{signed}"), Base64UrlEncoder.DecodeBytes(signature[2])))
                    return Unauthorized();
            }
            finally { factory.ReleaseSignatureProvider(verifier); }
        }
        catch (FormatException) { return Unauthorized(); }
        catch (ArgumentException) { return Unauthorized(); }

        AuthEmail email;
        try
        {
            using var json = JsonDocument.Parse(payload);
            var message = json.RootElement;
            var data = message.GetProperty("event_data");
            var type = message.GetProperty("event_type").GetString();
            var recipient = message.GetProperty("user").GetProperty("email").GetString();
            var eventId = message.GetProperty("event_id").GetString();
            if (recipient is null || !SchoolEmail.IsRecipientAddress(recipient)
                || string.IsNullOrWhiteSpace(eventId) || eventId.Length > 128) return BadRequest();
            email = type switch
            {
                "send.otp" when data.GetProperty("otp_code").GetString() is { Length: 6 } code
                    && code.All(char.IsAsciiDigit) => new(eventId, recipient, "Your Safety First code",
                        $"Your Safety First code is {code}.", $"<p>Your Safety First code is <strong>{code}</strong>.</p>"),
                "send.magic_link" when Uri.TryCreate(data.GetProperty("link_url").GetString(), UriKind.Absolute, out var link)
                    && link.Scheme == "https" => new(eventId, recipient, "Your Safety First account link",
                        $"Open your Safety First account link: {link.AbsoluteUri}",
                        $"""<p><a href="{WebUtility.HtmlEncode(link.AbsoluteUri)}">Open your Safety First account link</a></p>"""),
                _ => throw new JsonException()
            };
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return BadRequest();
        }

        var apiKey = config["RESEND_API_KEY"];
        var from = config["RESEND_FROM_EMAIL"];
        if (string.IsNullOrWhiteSpace(apiKey) || !System.Net.Mail.MailAddress.TryCreate(from, out _))
            return StatusCode(503);

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Headers.Add("Idempotency-Key", $"auth-email/{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(email.Id)))}");
        request.Content = JsonContent.Create(new
        {
            from,
            to = new[] { email.Recipient },
            subject = email.Subject,
            text = email.Text,
            html = SchoolEmail.InlineHeader() + email.Html,
            attachments = new[] { SchoolEmail.InlineLogo }
        });
        try
        {
            using var client = http.CreateClient();
            using var response = await client.SendAsync(request, ct);
            return response.IsSuccessStatusCode ? Ok() : StatusCode(503);
        }
        catch (HttpRequestException) { return StatusCode(503); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return StatusCode(503); }
    }

    private sealed record AuthEmail(string Id, string Recipient, string Subject, string Text, string Html);
}
