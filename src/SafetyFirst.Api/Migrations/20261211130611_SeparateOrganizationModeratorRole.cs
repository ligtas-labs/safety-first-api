using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SafetyFirst.Api.Migrations
{
    /// <inheritdoc />
    public partial class SeparateOrganizationModeratorRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE users AS account
                SET role = 'organization_moderator'
                FROM organization_memberships AS membership
                WHERE membership.user_id = account.id
                    AND membership.is_manager AND account.role = 'teacher';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE users AS account
                SET role = 'teacher'
                FROM organization_memberships AS membership
                WHERE membership.user_id = account.id
                    AND membership.is_manager AND account.role = 'organization_moderator';
                """);
        }
    }
}
