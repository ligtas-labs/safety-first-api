using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SafetyFirst.Api.Migrations
{
    /// <inheritdoc />
    public partial class AssignCoursesToTeachers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "teacher_course_assignments",
                columns: table => new
                {
                    teacher_id = table.Column<Guid>(type: "uuid", nullable: false),
                    course_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_teacher_course_assignments", x => new { x.teacher_id, x.course_id });
                    table.ForeignKey(
                        name: "FK_teacher_course_assignments_courses_course_id",
                        column: x => x.course_id,
                        principalTable: "courses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_teacher_course_assignments_organization_memberships_teacher~",
                        column: x => x.teacher_id,
                        principalTable: "organization_memberships",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_teacher_course_assignments_course_id",
                table: "teacher_course_assignments",
                column: "course_id");

            migrationBuilder.Sql("""
                INSERT INTO teacher_course_assignments (teacher_id, course_id)
                SELECT DISTINCT classroom.teacher_id, classroom.course_id
                FROM classes classroom
                JOIN courses course ON course.id = classroom.course_id
                    AND course.organization_id = classroom.organization_id
                JOIN organization_memberships membership ON membership.user_id = classroom.teacher_id
                    AND membership.organization_id = course.organization_id AND NOT membership.is_manager
                JOIN users teacher ON teacher.id = membership.user_id AND teacher.role = 'teacher';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "teacher_course_assignments");
        }
    }
}
