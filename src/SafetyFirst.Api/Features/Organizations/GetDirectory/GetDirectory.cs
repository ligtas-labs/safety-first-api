using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Features.Classes;
using SafetyFirst.Api.Features.Identity;

namespace SafetyFirst.Api.Features.Organizations;

public sealed partial class OrganizationController
{
    [HttpGet("directory")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<IActionResult> Directory(CancellationToken ct)
    {
        var manager = await Managers.Select(m => new DirectoryOrganization(m.OrganizationId, m.Organization.Name, m.Organization.Description)).SingleOrDefaultAsync(ct);
        if (manager is null) return Forbid();
        var people = await db.Memberships.Where(m => m.OrganizationId == manager.OrganizationId)
            .OrderBy(m => m.User.DisplayName).Select(m => new DirectoryMember(m.User.Id, m.User.DisplayName, m.User.Role, m.IsManager, m.SuspendedAt)).ToListAsync(ct);
        var classes = await (from classroom in db.Set<Classroom>()
                             join teacher in db.Set<UserAccount>() on classroom.TeacherId equals teacher.Id
                             where classroom.OrganizationId == manager.OrganizationId
                             orderby classroom.Course == null ? classroom.LegacyName ?? "Archived class" : classroom.Course.Title
                             select new DirectoryClass(
                                 classroom.Id,
                                 classroom.Course == null ? classroom.LegacyName ?? "Archived class" : classroom.Course.Title,
                                 classroom.TeacherId,
                                 teacher.DisplayName,
                                 (from enrollment in db.Set<Enrollment>()
                                  join member in db.Memberships on enrollment.StudentId equals member.UserId
                                  where enrollment.ClassId == classroom.Id && enrollment.Status == "approved"
                                      && member.OrganizationId == classroom.OrganizationId
                                  select new DirectoryStudent(member.User.Id, member.User.DisplayName)).ToList()
                             )).ToListAsync(ct);
        return Ok(new GetDirectoryResponse(manager, people, classes));
    }
}

public sealed record DirectoryOrganization(Guid OrganizationId, string Name, string Description);
public sealed record DirectoryMember(Guid Id, string DisplayName, string Role, bool IsManager, DateTimeOffset? SuspendedAt);
public sealed record DirectoryStudent(Guid Id, string DisplayName);
public sealed record DirectoryClass(Guid Id, string Name, Guid TeacherId, string TeacherName, List<DirectoryStudent> Roster);
public sealed record GetDirectoryResponse(DirectoryOrganization Organization, List<DirectoryMember> People, List<DirectoryClass> Classes);
