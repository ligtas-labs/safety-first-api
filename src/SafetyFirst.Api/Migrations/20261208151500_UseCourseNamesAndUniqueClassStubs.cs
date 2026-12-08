using Microsoft.EntityFrameworkCore.Migrations;

namespace SafetyFirst.Api.Migrations;

public partial class UseCourseNamesAndUniqueClassStubs : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn("name", "classes", "legacy_name");
        migrationBuilder.AlterColumn<string>(
            name: "legacy_name", table: "classes", type: "text", nullable: true,
            oldClrType: typeof(string), oldType: "text");
        migrationBuilder.Sql("""
            UPDATE classes
            SET stub_code = NULLIF(upper(btrim(stub_code)), '')
            WHERE stub_code IS NOT NULL;

            DO $$
            BEGIN
                IF EXISTS (
                    SELECT 1 FROM classes WHERE course_id IS NOT NULL AND stub_code IS NOT NULL
                    GROUP BY course_id, stub_code HAVING count(*) > 1
                ) THEN
                    RAISE EXCEPTION 'Resolve duplicate class stub codes within each course before applying this migration.';
                END IF;
            END $$;
            """);
        migrationBuilder.CreateIndex(
            name: "IX_classes_course_id_stub_code", table: "classes",
            columns: new[] { "course_id", "stub_code" }, unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("IX_classes_course_id_stub_code", "classes");
        migrationBuilder.Sql("""
            UPDATE classes AS class
            SET legacy_name = course.title
            FROM courses AS course
            WHERE class.course_id = course.id AND class.legacy_name IS NULL;

            UPDATE classes SET legacy_name = 'Archived class' WHERE legacy_name IS NULL;
            """);
        migrationBuilder.AlterColumn<string>(
            name: "legacy_name", table: "classes", type: "text", nullable: false,
            oldClrType: typeof(string), oldType: "text", oldNullable: true);
        migrationBuilder.RenameColumn("legacy_name", "classes", "name");
    }
}
