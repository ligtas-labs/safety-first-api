namespace SafetyFirst.Api.Common.Email;

public sealed record EmailMessage(string Template, string Subject, Dictionary<string, string> Variables);

public interface IEmailService
{
    bool HasSender { get; }
    bool IsConfigured { get; }
    Task<bool> SendAsync(string recipient, EmailMessage message, string idempotencyKey, CancellationToken ct);
}
