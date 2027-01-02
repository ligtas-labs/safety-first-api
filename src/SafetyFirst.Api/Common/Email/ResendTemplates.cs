using System.Text.Json;

namespace SafetyFirst.Api.Common.Email;

internal static class ResendTemplates
{
    public static EmailMessage Invitation(string school, string role, Uri link) =>
        new("account-invitation", new()
        {
            ["ORGANIZATION_NAME"] = school,
            ["INVITATION_ROLE"] = role,
            ["INVITATION_URL"] = link.AbsoluteUri
        });

    public static EmailMessage TeacherRequest(bool? approved, string school, Uri origin) => approved switch
    {
        null => new("teacher-join-request", new()
        {
            ["ORGANIZATION_NAME"] = school,
            ["REQUESTS_URL"] = new Uri(origin, "/organization/requests").AbsoluteUri
        }),
        true => new("teacher-request-approved", new()
        {
            ["ORGANIZATION_NAME"] = school,
            ["APP_URL"] = new Uri(origin, "/").AbsoluteUri
        }),
        false => new("teacher-request-declined", new() { ["ORGANIZATION_NAME"] = school })
    };

    public static EmailMessage Code(string? purpose, string code) => new(purpose switch
    {
        "email-verification" => "email-verification-code",
        "forget-password" => "password-reset-code",
        "sign-in" or null => "sign-in-code",
        _ => throw new JsonException()
    }, new() { ["OTP_CODE"] = code });

    public static EmailMessage Link(string? purpose, Uri link) => new(purpose switch
    {
        "email-verification" => "email-verification",
        "forget-password" => "password-reset",
        "sign-in" or null => "magic-link",
        _ => throw new JsonException()
    }, new() { ["LINK_URL"] = link.AbsoluteUri });
}
