using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SafetyFirst.Api.Data;

namespace SafetyFirst.Api.Migrations;

[DbContext(typeof(SafetyFirstDbContext))]
[Migration("20261227131500_HeightFieldChecklist")]
public sealed class HeightFieldChecklist : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $height$
            BEGIN
             IF current_database() <> 'safetyfirst_test' AND current_setting('safetyfirst.height_preview',true) IS DISTINCT FROM 'on' THEN RETURN; END IF;
             INSERT INTO modules (id,code,title,sequence_no,kind) VALUES ('a302facc-99fc-401d-b85f-37eff55e2921','work_at_height','Work at Height',2,'tutorial') ON CONFLICT (code) DO NOTHING;
             INSERT INTO rubric_versions (id,version_label,passing_rules,review_record,published_at)
             VALUES ('6c2f422c-9c61-436e-b389-2bbc5c732570','wah_field_1',
             '{"minimum_mean":3,"minimum_area":2,"essential_by_stage":true,"rating_thresholds":[60,80,100],"points_per_item":1,"omission":0,"aggregate":"equal_area_mean"}',
             '{"status":"pending_review","purpose":"practice","release_gate":"LIG-89"}',NULL)
             ON CONFLICT (id) DO NOTHING;
             INSERT INTO rubric_criteria(id,rubric_version_id,area_code,requirement_code,essential,evaluation_type,evaluation_config,explanation)
             SELECT md5('wah_field_1/'||code)::uuid,'6c2f422c-9c61-436e-b389-2bbc5c732570',area,code,critical,'checklist',jsonb_build_object('applies_to',target),description
             FROM (VALUES
             ('hazard_identification','condition',false,'each_initial','Recognize the condition visible at this location.'),
             ('hazard_identification','people',false,'each_initial','Identify the groups exposed.'),
             ('risk_assessment','likelihood',false,'each_initial','Select likelihood from the case matrix.'),
             ('risk_assessment','severity',false,'each_initial','Select the credible severity.'),
             ('risk_assessment','priority',false,'initial','Rank the hazards by risk. Allow equivalent ties.'),
             ('protective_measures','existing',false,'each_initial','Identify existing protection.'),
             ('protective_measures','harm',false,'each_initial','Identify the possible harm.'),
             ('protective_measures','control',false,'each_initial','Choose a suitable measure.'),
             ('protective_measures','reason',false,'each_initial','Explain why it addresses the exposure.'),
             ('protective_measures','fall',true,'exposed_height','Recognize an exposed edge, unsafe access or incomplete deck and prevent use pending correction.'),
             ('protective_measures','verification',true,'unverified_equipment','Hold equipment with mismatched inspection evidence for qualified review.'),
             ('protective_measures','overhead',true,'exposed_below','Separate ground crews from overhead work or suspend conflicting activities.'),
             ('reassessment','change',false,'each_changed','Identify each changed condition.'),
             ('reassessment','new_likelihood',false,'each_changed','Revise likelihood.'),
             ('reassessment','new_severity',false,'each_changed','Revise severity.'),
             ('reassessment','new_control',false,'each_changed','Update protection for this condition.'),
             ('reassessment','wet_wiring',true,'rain','Prevent exposure to wet wiring pending qualified verification.'),
             ('reassessment','replacement',true,'equipment','Verify replacement records before release.'),
             ('reassessment','route_conflict',true,'delivery','Keep pedestrians out of the delivery conflict.'),
             ('safety_planning','owner',false,'plan','Assign safety responsibilities.'),
             ('safety_planning','procedure',false,'plan','Select a procedure within the permit.'),
             ('safety_planning','resources',false,'plan','Allocate required protection.'),
             ('safety_planning','briefing',false,'plan','Brief workers on their tasks.'),
             ('emergency_preparedness','equipment',false,'plan','Choose emergency equipment.'),
             ('emergency_preparedness','exit',false,'plan','Choose an available exit.'),
             ('emergency_preparedness','assembly',false,'plan','Locate the assembly point specified by the permit.'),
             ('emergency_preparedness','count',false,'plan','Account for everyone on the log.'),
             ('emergency_preparedness','response',true,'fire_or_earthquake','Follow the site response procedure and respect re-entry restrictions.'),
             ('documentation','record',false,'each_entry','Record the required inspection evidence.'),
             ('documentation','correction',false,'each_finding','Document a corrective response.'),
             ('documentation','release',true,'each_decision','Defer work while critical findings remain unresolved.')
             ) AS items(area,code,critical,target,description)
             ON CONFLICT (id) DO NOTHING;
             INSERT INTO scenario_versions(id,module_id,rubric_version_id,variant_code,version_no,package_url,package_sha256,status,reviewed_at)
             SELECT '6c2f422c-9c61-436e-b389-2bbc5c732571',m.id,r.id,'wah_site_1',1,'/api/attempts/hirac/rubric/work_at_height',encode(sha256(convert_to(r.passing_rules::text,'UTF8')),'hex'),'draft',NULL
             FROM modules m CROSS JOIN rubric_versions r WHERE m.code='work_at_height' AND r.id='6c2f422c-9c61-436e-b389-2bbc5c732570'
             ON CONFLICT (id) DO NOTHING;
            END $height$;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DELETE FROM scenario_versions WHERE id='6c2f422c-9c61-436e-b389-2bbc5c732571' AND status='draft';
            DELETE FROM rubric_criteria WHERE rubric_version_id='6c2f422c-9c61-436e-b389-2bbc5c732570';
            DELETE FROM rubric_versions WHERE id='6c2f422c-9c61-436e-b389-2bbc5c732570' AND published_at IS NULL;
            """);
    }
}
