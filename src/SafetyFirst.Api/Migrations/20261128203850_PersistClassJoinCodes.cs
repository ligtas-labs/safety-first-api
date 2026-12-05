using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SafetyFirst.Api.Migrations
{
    /// <inheritdoc />
    public partial class PersistClassJoinCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "join_code",
                table: "classes",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "join_code",
                table: "classes");
        }
    }
}
