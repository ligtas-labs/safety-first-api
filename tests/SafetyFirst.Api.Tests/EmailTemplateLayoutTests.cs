using System.Text.RegularExpressions;
using Xunit;

namespace SafetyFirst.Api.Tests;

public class EmailTemplateLayoutTests
{
    private static string ReadTemplate(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "EmailTemplates", name));

    [Theory]
    [InlineData("account-invitation.html")]
    [InlineData("teacher-join-request.html")]
    [InlineData("teacher-request-approved.html")]
    [InlineData("teacher-request-declined.html")]
    public void Organization_name_has_a_fixed_table_and_wraps(string name)
    {
        var html = ReadTemplate(name);
        Assert.Contains("table-layout: fixed;", html);
        Assert.Matches(
            @"<span\s+style=""\s*word-break:\s*break-word;\s*word-wrap:\s*break-word;\s*overflow-wrap:\s*anywhere;?\s*""\s*>\s*\{\{\{ORGANIZATION_NAME\}\}\}\s*</span\s*>",
            html);
    }

    [Fact]
    public void Invitation_role_wraps()
    {
        var html = ReadTemplate("account-invitation.html");
        Assert.Matches(
            @"<strong\s+style=""\s*word-break:\s*break-word;\s*word-wrap:\s*break-word;\s*overflow-wrap:\s*anywhere;?\s*""\s*>\s*\{\{\{INVITATION_ROLE\}\}\}\s*</strong\s*>",
            html);
    }

    [Theory]
    [InlineData("sign-in-code.html", "Use this one-time code to sign in to Safety First.")]
    [InlineData("password-reset-code.html", "Use this one-time code to reset your password.")]
    [InlineData("email-verification-code.html", "Use this one-time code to verify your email address.")]
    public void Code_templates_have_hidden_preheaders_and_wrapping(string name, string preview)
    {
        var html = ReadTemplate(name);
        Assert.Matches(
            @"<div\s+style=""\s*display:\s*none;\s*max-height:\s*0;\s*max-width:\s*0;\s*overflow:\s*hidden;\s*opacity:\s*0;\s*mso-hide:\s*all;\s*font-size:\s*1px;\s*line-height:\s*1px;?\s*""\s*>\s*"
                + Regex.Escape(preview)
                + @"\s*</div\s*>",
            html);
        Assert.Contains("table-layout: fixed;", html);
        Assert.Matches(
            @"<strong\s+style=""[^""]*word-break:\s*break-all;\s*word-wrap:\s*break-word;\s*overflow-wrap:\s*anywhere;[^""]*""\s*>\s*\{\{\{OTP_CODE\}\}\}\s*</strong\s*>",
            html);
    }
}
