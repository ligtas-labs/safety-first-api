using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SafetyFirst.Api.Migrations
{
    /// <inheritdoc />
    public partial class StandardizeCourseTitleLength : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "original_title",
                table: "courses",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE courses
                SET original_title = title, title = rtrim(left(title, 79)) || chr(8230)
                WHERE char_length(title) > 80;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "title",
                table: "courses",
                type: "character varying(80)",
                maxLength: 80,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(160)",
                oldMaxLength: 160);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "title",
                table: "courses",
                type: "character varying(160)",
                maxLength: 160,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80);

            migrationBuilder.Sql("""
                UPDATE courses
                SET title = original_title
                WHERE original_title IS NOT NULL
                    AND title = rtrim(left(original_title, 79)) || chr(8230);
                """);

            migrationBuilder.DropColumn(
                name: "original_title",
                table: "courses");
        }
    }
}
