using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SafetyFirst.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddOrganizationRecordDates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "requested_at",
                table: "teacher_join_requests",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "CURRENT_TIMESTAMP");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "sent_at",
                table: "teacher_invitations",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "CURRENT_TIMESTAMP");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "created_at",
                table: "organizations",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "CURRENT_TIMESTAMP");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "joined_at",
                table: "organization_memberships",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "CURRENT_TIMESTAMP");

            // Existing invitation links were issued with a fixed 72-hour lifetime.
            migrationBuilder.Sql("UPDATE teacher_invitations SET sent_at = expires_at - interval '72 hours' WHERE isfinite(expires_at);");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "requested_at",
                table: "teacher_join_requests");

            migrationBuilder.DropColumn(
                name: "sent_at",
                table: "teacher_invitations");

            migrationBuilder.DropColumn(
                name: "created_at",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "joined_at",
                table: "organization_memberships");
        }
    }
}
