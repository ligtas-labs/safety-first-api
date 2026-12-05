using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SafetyFirst.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCoursesAndClassOfferings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "join_code_prefix",
                table: "organizations",
                type: "character varying(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "course_id",
                table: "classes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "stub_code",
                table: "classes",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "courses",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_courses", x => x.id);
                    table.UniqueConstraint("AK_courses_id_organization_id", x => new { x.id, x.organization_id });
                    table.ForeignKey(
                        name: "FK_courses_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_classes_course_id_organization_id",
                table: "classes",
                columns: new[] { "course_id", "organization_id" });

            migrationBuilder.CreateIndex(
                name: "IX_courses_organization_id_code",
                table: "courses",
                columns: new[] { "organization_id", "code" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_classes_courses_course_id_organization_id",
                table: "classes",
                columns: new[] { "course_id", "organization_id" },
                principalTable: "courses",
                principalColumns: new[] { "id", "organization_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_classes_courses_course_id_organization_id",
                table: "classes");

            migrationBuilder.DropTable(
                name: "courses");

            migrationBuilder.DropIndex(
                name: "IX_classes_course_id_organization_id",
                table: "classes");

            migrationBuilder.DropColumn(
                name: "join_code_prefix",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "course_id",
                table: "classes");

            migrationBuilder.DropColumn(
                name: "stub_code",
                table: "classes");
        }
    }
}
