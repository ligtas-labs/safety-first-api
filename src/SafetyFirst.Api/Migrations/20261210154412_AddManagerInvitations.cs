using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SafetyFirst.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddManagerInvitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "delivery_failed_at",
                table: "teacher_invitations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_manager",
                table: "teacher_invitations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "revoked_at",
                table: "teacher_invitations",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "delivery_failed_at",
                table: "teacher_invitations");

            migrationBuilder.DropColumn(
                name: "is_manager",
                table: "teacher_invitations");

            migrationBuilder.DropColumn(
                name: "revoked_at",
                table: "teacher_invitations");
        }
    }
}
