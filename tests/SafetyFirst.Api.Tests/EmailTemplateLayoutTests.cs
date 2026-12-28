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
        Assert.Contains("<span style=\"word-break: break-word; word-wrap: break-word; overflow-wrap: anywhere\">{{{ORGANIZATION_NAME}}}</span>", html);
    }
    [Fact]
    public void Invitation_role_wraps()
    {
        var html = ReadTemplate("account-invitation.html");
        Assert.Contains("<strong style=\"word-break: break-word; word-wrap: break-word; overflow-wrap: anywhere\">{{{INVITATION_ROLE}}}</strong>", html);
    }
    [Theory]
    [InlineData("sign-in-code.html", "Use this one-time code to sign in to Safety First.")]
    [InlineData("password-reset-code.html", "Use this one-time code to reset your password.")]
    [InlineData("email-verification-code.html", "Use this one-time code to verify your email address.")]
    public void Code_templates_have_hidden_preheaders_and_wrapping(string name, string preview)
    {
        var html = ReadTemplate(name);
        Assert.Contains("display:none;max-height:0;max-width:0;overflow:hidden;opacity:0;mso-hide:all;font-size:1px;line-height:1px;\">" + preview + "</div>", html);
        Assert.Contains("table-layout: fixed;", html);
        Assert.Matches(@"<strong style=""[^""]*word-break: break-all; word-wrap: break-word; overflow-wrap: anywhere;[^""]*"">\s*\{\{\{OTP_CODE\}\}\}\s*</strong>", html);
    }
}
