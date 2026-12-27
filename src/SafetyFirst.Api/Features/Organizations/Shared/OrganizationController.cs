using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SafetyFirst.Api.Data;

namespace SafetyFirst.Api.Features.Organizations;

[ApiController, Authorize, Route("api/organization")]
public sealed partial class OrganizationController(SafetyFirstDbContext db, IConfiguration config) : ControllerBase
{
    private IQueryable<OrganizationMembership> Managers => db.CallerModeratorMembership(User);
}
