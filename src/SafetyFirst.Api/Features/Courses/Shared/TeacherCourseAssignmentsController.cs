using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Data;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Courses;

[Authorize, ApiController, Route("api/organization/members/{teacherId:guid}/courses")]
public sealed partial class TeacherCourseAssignmentsController(SafetyFirstDbContext db) : ControllerBase
{
    private Task<OrganizationMembership?> Manager(CancellationToken ct) =>
        db.CallerModeratorMembership(User).SingleOrDefaultAsync(ct);

    private IQueryable<OrganizationMembership> Teachers(Guid organizationId, Guid teacherId) =>
        SchoolTeachers(organizationId).Where(m => m.UserId == teacherId);

    private IQueryable<OrganizationMembership> SchoolTeachers(Guid organizationId) =>
        db.Memberships.Where(m => m.OrganizationId == organizationId && !m.IsManager
            && m.User.Role == "teacher" && m.User.DisabledAt == null);

    private Task<int> LockAssignments(Guid organizationId, CancellationToken ct) =>
        db.Organizations.Where(o => o.Id == organizationId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.Name, o => o.Name), ct);

    private static bool DistinctIds(Guid[] ids) =>
        !ids.Contains(Guid.Empty) && ids.Distinct().Count() == ids.Length;
}
