using SafetyFirst.Api.Common.Email;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SafetyFirst.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Organizations;

[Authorize, ApiController, Route("api/organization/teacher-requests")]
public sealed partial class TeacherRequestsController(SafetyFirstDbContext db, IEmailService mail, IConfiguration config, ILogger<TeacherRequestsController> logger) : ControllerBase
{
    private async Task Notify(string recipient, Guid schoolId, Guid teacherId, string template, string subject, CancellationToken ct)
    {
        if (!Uri.TryCreate(config["WebOrigin"], UriKind.Absolute, out var origin)
            || (origin.Scheme != "https" && !(origin.IsLoopback && origin.Scheme == "http")))
        {
            logger.LogWarning("Invalid WebOrigin for {Template}", template);
            return;
        }
        var school = await db.Organizations.Where(o => o.Id == schoolId).Select(o => o.Name).SingleAsync(ct);
        var message = new EmailMessage(template, subject, new() { ["ORGANIZATION_NAME"] = school });
        if (template == "teacher-join-request")
            message.Variables["REQUESTS_URL"] = new Uri(origin, "/organization/requests").AbsoluteUri;
        if (template == "teacher-request-approved")
            message.Variables["APP_URL"] = new Uri(origin, "/").AbsoluteUri;
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(recipient)));
        await mail.SendAsync(recipient, message, $"{template}/{schoolId}/{teacherId}/{hash}", ct);
    }

    private IQueryable<OrganizationMembership> Managers => db.CallerModeratorMembership(User);
}
