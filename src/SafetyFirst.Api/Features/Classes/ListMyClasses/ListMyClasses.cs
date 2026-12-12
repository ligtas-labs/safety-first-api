using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Features.Identity;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Features.Classes;

public sealed partial class ClassesController
{
    [HttpGet]
    [ProducesResponseType<ListMyClassesResponse[]>(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [EndpointSummary("List the caller's classes and enrollment statuses")]
    [EndpointDescription("Teachers receive their own roster and pending requests. Students receive only their own status. Set enrolledOnly=true to list approved student memberships only.")]
    public async Task<IActionResult> Mine([FromQuery] bool archived, [FromQuery] bool enrolledOnly, CancellationToken ct)
    {
        var member = await db.CallerMembership(User).Include(m => m.User).SingleOrDefaultAsync(ct);
        if (member is null) return Forbid();
        var classes = (archived ? ArchivedClasses() : ActiveClasses()).Where(c => c.OrganizationId == member.OrganizationId);
        if (member.User.Role == "teacher")
            return Ok(await classes.Where(c => c.TeacherId == member.UserId).Select(c => new ListMyClassesResponse(c.Id, c.Course == null ? c.LegacyName ?? "Archived class" : c.Course.Title, c.CourseId, c.Course == null ? null : c.Course.Code, c.StubCode, c.Term, c.StartsOn, c.EndsOn, archived, member.User.DisplayName, null, archived ? null : c.JoinCode, archived ? null : c.CodeExpiresAt, (from e in db.Set<Enrollment>()
                                                                                                                                                                                                                                                                                                                                                                                                         join m in db.Memberships on e.StudentId equals m.UserId
                                                                                                                                                                                                                                                                                                                                                                                                         where e.ClassId == c.Id && m.OrganizationId == c.OrganizationId && !archived && e.Status == "pending"
                                                                                                                                                                                                                                                                                                                                                                                                         orderby m.User.DisplayName, e.Id
                                                                                                                                                                                                                                                                                                                                                                                                         select new EnrollmentPerson(e.Id, m.User.DisplayName)).ToList(),
                (from e in db.Set<Enrollment>()
                 join m in db.Memberships on e.StudentId equals m.UserId
                 where e.ClassId == c.Id && m.OrganizationId == c.OrganizationId && e.Status == "approved"
                 orderby m.User.DisplayName, e.Id
                 select new EnrollmentPerson(e.Id, m.User.DisplayName)).ToList())).ToListAsync(ct));
        if (member.User.Role != "student") return Forbid();
        return Ok(await (from c in classes
                         join e in db.Set<Enrollment>() on c.Id equals e.ClassId
                         join teacher in db.Set<UserAccount>() on c.TeacherId equals teacher.Id
                         where e.StudentId == member.UserId && (!(archived || enrolledOnly) || e.Status == "approved")
                         select new ListMyClassesResponse(c.Id, c.Course == null ? c.LegacyName ?? "Archived class" : c.Course.Title, c.CourseId, c.Course == null ? null : c.Course.Code, c.StubCode, c.Term, c.StartsOn, c.EndsOn, archived, teacher.DisplayName, e.Status, null, null, null, null)).ToListAsync(ct));
    }
}
