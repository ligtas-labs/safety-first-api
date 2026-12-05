using Microsoft.EntityFrameworkCore;
using SafetyFirst.Api.Data;
using Xunit;

namespace SafetyFirst.Api.Tests;

public sealed class OrganizationSchemaTests
{
    [Fact]
    public void Membership_enforces_one_organization_per_account()
    {
        using var db = new SafetyFirstDbContext(new DbContextOptionsBuilder<SafetyFirstDbContext>()
            .UseNpgsql("Host=localhost;Database=model_only").Options);
        var membership = Assert.Single(db.Model.GetEntityTypes(),
            entity => entity.GetTableName() == "organization_memberships");
        Assert.Equal("UserId", Assert.Single(membership.FindPrimaryKey()!.Properties).Name);
        Assert.Contains(membership.GetForeignKeys(),
            key => key.PrincipalEntityType.GetTableName() == "organizations");
    }
}
