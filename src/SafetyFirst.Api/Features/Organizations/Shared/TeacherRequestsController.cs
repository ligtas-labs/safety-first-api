using SafetyFirst.Api.Common.Email;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SafetyFirst.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace SafetyFirst.Api.Features.Organizations;

[Authorize, ApiController, Route("api/organization/teacher-requests")]
public sealed partial class TeacherRequestsController(SafetyFirstDbContext db, IEmailService mail, IConfiguration config, ILogger<TeacherRequestsController> logger) : ControllerBase
{
    private async Task Notify(string recipient, Guid schoolId, Guid teacherId, bool? approved, CancellationToken ct)
    {
        if (!Uri.TryCreate(config["WebOrigin"], UriKind.Absolute, out var origin)
            || (origin.Scheme != "https" && !(origin.IsLoopback && origin.Scheme == "http")))
        {
            logger.LogWarning("Invalid WebOrigin for teacher notification");
            return;
        }
        var school = await db.Organizations.Where(o => o.Id == schoolId).Select(o => o.Name).SingleAsync(ct);
        var message = ResendTemplates.TeacherRequest(approved, school, origin);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(recipient)));
        await mail.SendAsync(recipient, message, $"{message.Template}/{schoolId}/{teacherId}/{hash}", ct);
    }

    private IQueryable<OrganizationMembership> Managers => db.CallerModeratorMembership(User);
}
