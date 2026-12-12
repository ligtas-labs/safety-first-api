using SafetyFirst.Api.Common.Email;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace SafetyFirst.Api.Features.Identity;

[AllowAnonymous, ApiController, Route("api/auth/email-webhook")]
public sealed class AuthEmailController(IOptionsMonitor<JwtBearerOptions> authentication,
    IEmailService mail) : ControllerBase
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

        SendAuthEmailRequest email;
        try
        {
            using var json = JsonDocument.Parse(payload);
            var message = json.RootElement;
            var data = message.GetProperty("event_data");
            var type = message.GetProperty("event_type").GetString();
            var recipient = message.GetProperty("user").GetProperty("email").GetString();
            var eventId = message.GetProperty("event_id").GetString();
            if (recipient is null || !ResendEmailService.IsRecipientAddress(recipient)
                || string.IsNullOrWhiteSpace(eventId) || eventId.Length > 128) return BadRequest();
            var otp = type == "send.otp";
            var purpose = data.TryGetProperty(otp ? "otp_type" : "link_type", out var field) ? field.GetString() : null;
            var (name, title) = purpose switch
            {
                "email-verification" => ("email-verification", "Verify your email"),
                "forget-password" => ("password-reset", "Reset your password"),
                "sign-in" or null => ("sign-in", "Sign in to Safety First"),
                _ => throw new JsonException()
            };
            var subject = title + " | Safety First";
            EmailMessage content = type switch
            {
                "send.otp" when data.GetProperty("otp_code").GetString() is { Length: 6 } code
                    && code.All(char.IsAsciiDigit) => new(name + "-code", subject, new() { ["OTP_CODE"] = code }),
                "send.magic_link" when Uri.TryCreate(data.GetProperty("link_url").GetString(), UriKind.Absolute, out var link)
                    && link.Scheme == "https" => new(name == "sign-in" ? "magic-link" : name, subject, new() { ["LINK_URL"] = link.AbsoluteUri }),
                _ => throw new JsonException()
            };
            email = new(eventId, recipient, content);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return BadRequest();
        }

        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(email.Id)));
        return await mail.SendAsync(email.Recipient, email.Content, $"auth-email/{hash}", ct) ? Ok() : StatusCode(503);
    }
}
