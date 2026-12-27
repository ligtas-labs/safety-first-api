using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Identity;

namespace SafetyFirst.Api.Features.Organizations;

internal static class OrganizationAccess
{
    public static bool IsSuperadmin(this ClaimsPrincipal principal, IConfiguration config) =>
        principal.FindFirst("sub")?.Value is { Length: > 0 } subject
        && bool.TryParse(principal.FindFirst("emailVerified")?.Value, out var verified) && verified
        && config.GetSection("PlatformAdministration:SuperadminSubjects").GetChildren()
            .Any(entry => string.Equals(entry.Value, subject, StringComparison.Ordinal));

    public static IQueryable<UserAccount> ActiveCaller(this SafetyFirstDbContext db, ClaimsPrincipal principal)
    {
        var subject = principal.FindFirst("sub")?.Value;
        var verified = bool.TryParse(principal.FindFirst("emailVerified")?.Value, out var value) && value;
        return db.Set<UserAccount>().Where(x => verified && subject != null && x.NeonAuthSubject == subject && x.DisabledAt == null);
    }

    public static IQueryable<OrganizationMembership> CallerModeratorMembership(this SafetyFirstDbContext db, ClaimsPrincipal principal) =>
        db.CallerMembership(principal).Where(m => m.IsManager && m.User.Role == "organization_moderator");

    public static IQueryable<OrganizationMembership> CallerMembership(this SafetyFirstDbContext db, ClaimsPrincipal principal)
    {
        var ids = db.ActiveCaller(principal).Select(u => u.Id);
        return db.Memberships.Where(m => ids.Contains(m.UserId) && m.Organization.DisabledAt == null && m.SuspendedAt == null);
    }
}
