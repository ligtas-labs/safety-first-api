using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SafetyFirst.Api.Data;

namespace SafetyFirst.Api.Features.Identity;

[Authorize, ApiController, Route("api/account")]
public sealed partial class AccountController(SafetyFirstDbContext db, IConfiguration config) : ControllerBase
{
    private string? Subject => User.FindFirst("sub")?.Value;

    private bool Verified => !string.IsNullOrWhiteSpace(Subject)
        && bool.TryParse(User.FindFirst("emailVerified")?.Value, out var verified) && verified;

    private IQueryable<UserAccount> Caller => db.Set<UserAccount>().Where(x => x.NeonAuthSubject == Subject);
}
