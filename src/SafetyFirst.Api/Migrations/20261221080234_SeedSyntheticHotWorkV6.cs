using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SafetyFirst.Api.Migrations
{
    /// <inheritdoc />
    public partial class SeedSyntheticHotWorkV6 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Local fixture only. Reviewed production content needs its own versioned migration.
            migrationBuilder.Sql("""
                DO $fixture$
                DECLARE
                    module_key uuid;
                    rubric_key uuid;
                BEGIN
                    IF current_setting('safetyfirst.synthetic_hot_work', true) IS DISTINCT FROM 'on' THEN
                        RETURN;
                    END IF;
                    IF current_database() NOT IN ('safetyfirst_test', 'safetyfirst_dev') THEN
                        RAISE EXCEPTION 'Synthetic content requires a disposable development or test database';
                    END IF;

                    INSERT INTO modules (id, code, title, sequence_no, kind)
                    VALUES ('b067e788-bd52-4e04-95d5-24eaec84fd31', 'hot_work', 'Hot work', 1, 'tutorial')
                    ON CONFLICT DO NOTHING;
                    SELECT id INTO STRICT module_key FROM modules WHERE code = 'hot_work' AND kind = 'tutorial';

                    INSERT INTO rubric_versions (id, version_label, passing_rules, review_record, published_at)
                    SELECT 'e074f13e-093e-43eb-8ec5-c8cc6cb66b39', 'hot_work_rubric_v1',
                           '{"minimum_mean":3,"minimum_area":2}', '{"synthetic":true}', now()
                    WHERE NOT EXISTS (SELECT FROM rubric_versions WHERE version_label = 'hot_work_rubric_v1')
                    ON CONFLICT DO NOTHING;
                    SELECT id INTO STRICT rubric_key FROM rubric_versions WHERE version_label = 'hot_work_rubric_v1';

                    INSERT INTO scenario_versions (id, module_id, rubric_version_id, variant_code, version_no,
                                                   package_url, package_sha256, status, reviewed_at)
                    SELECT 'bf7c9866-97cc-48c1-b0c4-32806e0605e3', module_key, rubric_key, 'hot_work', 6,
                           'https://example.test/hot_work_v6.json',
                           '5c3fb75eb65d4a273a6d7bf756e0efd97b78278ef798585e18df52810e602d8c', 'published', now()
                    FROM rubric_versions WHERE id = rubric_key AND published_at IS NOT NULL
                        AND review_record @> '{"synthetic":true}'
                    ON CONFLICT DO NOTHING;

                    IF (SELECT count(*) FROM scenario_versions WHERE module_id = module_key AND variant_code = 'hot_work' AND version_no = 6) <> 1
                       OR NOT EXISTS (
                           SELECT FROM scenario_versions s JOIN rubric_versions r ON r.id = s.rubric_version_id
                           WHERE s.module_id = module_key AND s.rubric_version_id = rubric_key
                             AND s.variant_code = 'hot_work' AND s.version_no = 6 AND s.status = 'published'
                             AND r.published_at IS NOT NULL AND s.reviewed_at IS NOT NULL
                             AND s.package_url = 'https://example.test/hot_work_v6.json'
                             AND (s.package_sha256 = '5c3fb75eb65d4a273a6d7bf756e0efd97b78278ef798585e18df52810e602d8c'
                                  OR s.package_sha256 = repeat('0', 64) AND r.review_record = '{}'::jsonb)
                       ) THEN
                        RAISE EXCEPTION 'Incompatible Hot Work fixture. Use a fresh disposable database';
                    END IF;
                END $fixture$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Preserve pre-existing rows and foreign keys from saved attempts.
        }
    }
}
