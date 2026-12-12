namespace SafetyFirst.Api.Features.Identity;

internal sealed record SendAuthEmailRequest(string Id, string Recipient, string Subject, string Text, string Html);
