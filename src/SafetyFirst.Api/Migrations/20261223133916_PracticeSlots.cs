using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SafetyFirst.Api.Migrations
{
    /// <inheritdoc />
    public partial class PracticeSlots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $seed$
                BEGIN
                  IF current_database() <> 'safetyfirst_test' AND
                     (current_database() <> 'safetyfirst_dev' OR current_setting('safetyfirst.synthetic_height', true) IS DISTINCT FROM 'on')
                  THEN RETURN; END IF;
                  INSERT INTO modules (id,code,title,sequence_no,kind)
                  VALUES ('a302facc-99fc-401d-b85f-37eff55e2921','work_at_height','Work at Height',2,'tutorial')
                  ON CONFLICT DO NOTHING;
                  INSERT INTO rubric_versions (id,version_label,passing_rules,review_record,published_at)
                  VALUES ('a302facc-99fc-401d-b85f-37eff55e2922','provisional_wah_1',
                    '{"minimum_mean":3,"minimum_area":2,"essential_by_stage":true}','{"synthetic":true}',now())
                  ON CONFLICT DO NOTHING;
                  INSERT INTO scenario_versions (id,module_id,rubric_version_id,variant_code,version_no,package_url,package_sha256,status,reviewed_at)
                  SELECT 'a302facc-99fc-401d-b85f-37eff55e2923',m.id,r.id,'synthetic_wah_case_1',1,
                    'https://example.test/synthetic_wah_case_1.json',repeat('0',64),'published',now()
                  FROM modules m CROSS JOIN rubric_versions r WHERE m.code='work_at_height'
                    AND r.id='a302facc-99fc-401d-b85f-37eff55e2922' AND r.version_label='provisional_wah_1'
                    AND r.review_record @> '{"synthetic":true}'
                  ON CONFLICT DO NOTHING;
                END $seed$;
                """);
            migrationBuilder.CreateTable(
                name: "practice_slots",
                columns: table => new
                {
                    LearnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    ModuleCode = table.Column<string>(type: "text", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                    BaselineId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthorityRevision = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    GuidedDraft = table.Column<string>(type: "jsonb", nullable: true),
                    IndependentDraft = table.Column<string>(type: "jsonb", nullable: true),
                    LastIndependentId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_practice_slots", x => new { x.LearnerId, x.ModuleCode });
                    table.ForeignKey(
                        name: "FK_practice_slots_users_LearnerId",
                        column: x => x.LearnerId,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM scenario_versions WHERE id='a302facc-99fc-401d-b85f-37eff55e2923' AND variant_code='synthetic_wah_case_1';
                DELETE FROM rubric_versions WHERE id='a302facc-99fc-401d-b85f-37eff55e2922' AND version_label='provisional_wah_1';
                DELETE FROM modules WHERE id='a302facc-99fc-401d-b85f-37eff55e2921' AND code='work_at_height';
                """);
            migrationBuilder.DropTable(
                name: "practice_slots");
        }
    }
}
