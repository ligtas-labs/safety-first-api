using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SafetyFirst.Api.Data;

namespace SafetyFirst.Api.Features.Organizations;

[Authorize, ApiController, Route("api/organization/teacher-requests")]
public sealed partial class TeacherRequestsController(SafetyFirstDbContext db, IHttpClientFactory http, IConfiguration config, ILogger<TeacherRequestsController> logger) : ControllerBase
{
    private IQueryable<OrganizationMembership> Managers => db.CallerModeratorMembership(User);
}
