using SafetyFirst.Api.Common.Email;
namespace SafetyFirst.Api.Features.Identity;

internal sealed record SendAuthEmailRequest(string Id, string Recipient, EmailMessage Content);
