using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Data;

public sealed class SafetyFirstDbContext(DbContextOptions<SafetyFirstDbContext> options)
    : DbContext(options)
{
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<OrganizationMembership> Memberships => Set<OrganizationMembership>();
    public DbSet<TeacherJoinRequest> TeacherJoinRequests => Set<TeacherJoinRequest>();
    public DbSet<TeacherInvitation> TeacherInvitations => Set<TeacherInvitation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        InitialSchema.Configure(modelBuilder);
    }
}
