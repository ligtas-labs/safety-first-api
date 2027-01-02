using SafetyFirst.Api.Features.Attempts;
using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Features.Courses;
using SafetyFirst.Api.Features.Organizations;

namespace SafetyFirst.Api.Data;

public sealed class SafetyFirstDbContext(DbContextOptions<SafetyFirstDbContext> options)
    : DbContext(options)
{
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<OrganizationMembership> Memberships => Set<OrganizationMembership>();
    public DbSet<TeacherJoinRequest> TeacherJoinRequests => Set<TeacherJoinRequest>();
    public DbSet<TeacherCourseAssignment> TeacherCourseAssignments => Set<TeacherCourseAssignment>();
    public DbSet<TeacherInvitation> TeacherInvitations => Set<TeacherInvitation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Organization>().Property(o => o.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
        modelBuilder.Entity<OrganizationMembership>().Property(m => m.JoinedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
        modelBuilder.Entity<TeacherInvitation>().Property(i => i.SentAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
        modelBuilder.Entity<TeacherJoinRequest>().Property(r => r.RequestedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
        InitialSchema.Configure(modelBuilder);
        var slot = modelBuilder.Entity<PracticeSlot>();
        slot.ToTable("practice_slots");
        slot.HasKey(x => new { x.LearnerId, x.ModuleCode });
        slot.HasOne<Features.Identity.UserAccount>().WithMany().HasForeignKey(x => x.LearnerId);
        slot.Property(x => x.Revision).IsConcurrencyToken();
        slot.Property(x => x.GuidedDraft).HasColumnType("jsonb");
        slot.Property(x => x.IndependentDraft).HasColumnType("jsonb");
    }
}
