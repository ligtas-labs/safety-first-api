using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Identity;

namespace SafetyFirst.Api.Features.Organizations;

internal static class OrganizationAccess
{
    public static IQueryable<UserAccount> ActiveCaller(this SafetyFirstDbContext db, ClaimsPrincipal principal)
    {
        var subject = principal.FindFirst("sub")?.Value;
        var verified = bool.TryParse(principal.FindFirst("emailVerified")?.Value, out var value) && value;
        return db.Set<UserAccount>().Where(x => verified && subject != null && x.NeonAuthSubject == subject && x.DisabledAt == null);
    }

    public static IQueryable<OrganizationMembership> CallerMembership(this SafetyFirstDbContext db, ClaimsPrincipal principal)
    {
        var ids = db.ActiveCaller(principal).Select(u => u.Id);
        return db.Memberships.Where(m => ids.Contains(m.UserId));
    }
}
