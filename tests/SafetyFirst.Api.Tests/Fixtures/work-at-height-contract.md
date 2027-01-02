# Work at Height evidence review

This approved development example accompanies [the synthetic upload](hirac_work_at_height_proposed.json). Its version and choice identifiers are test data. Do not seed them as reviewed content. No photo paths, session values or learner IDs belong in the upload. Resolve the owner through the signed-in request.

## Evidence trace

The isolated Godot case practice test saved three complete practice_v4 rows. The first used the legacy equipment event with activity, edge_bay, equipment, platform, scaffold and traffic. The test explicitly selects legacy events and uses the definition count. The current local scene override requests four hazards. The fixture borrows the six identifiers, then deliberately changes the answers for a stage-gate example.

The practice repository stores a Godot dictionary in simulation-practice-v1.sqlite. It includes selection, initial and reassessment sheets, event history, start and completion times, records, PPE and practice_rubric.score. The flow upgrades the checklist to version 3 when it attaches that score. Neither this version nor practice_v4 is a published rubric ID.

Before this change, the Hot Work uploader read hirac-checkpoints.sqlite under hot-work. It requires format 2, complete stage, assessment and Unix timestamps. It sends clientAttemptId, deviceId, retryOfClientAttemptId, caseVersionId, reassessmentVersionId, rubricVersionId, startedAt, completedAt and two worksheets. The new uploader uses the same queue logic for both cases. Real practice_v4 evidence is retained locally in its original database until compatible definitions are available. Their local IDs, string times, state, revision, event and selection need an explicit mapping. Never import the old phone rows.

## Approved development contract

Keep the existing Hot Work contract valid. For new completions include the mode, authority revision, guided prerequisite, previous attempt, generated selection, event, locked worksheets, applicable decisions and local grade. The previous attempt is a history link. A transport retry repeats exactly the same immutable request. Draft updates have their own revisions and cannot finalize a result.

Variant and scenario IDs must resolve the exact selected hazard variants and material conditions on the server. Reject unknown IDs and impossible combinations. If the variant definition cannot reconstruct those conditions, include the per-slot variant IDs and initial conditions in the contract before enabling uploads. An intentional empty inspection requires confirmedNone. A missing sheet is incomplete.

## Provisional checklist for development

Paper 32, Chapter 3, Tables 6 and 7 assign one point per correct observable item and zero for an incorrect or omitted item. Use the pinned scenario to determine applicability before reading learner choices. Never infer inapplicability from missing evidence. Rate 100% as 4, at least 80% as 3, at least 60% as 2 and lower as 1. Compare the unrounded mean and the area minimum. A stage-specific essential miss independently fails the attempt.

| Area | Proposed binary checks | Current evidence gap |
| --- | --- | --- |
| Hazard identification | Check each generated hazard and exposed group separately at initial inspection. | Validate generated selection and explicit empty confirmation. |
| Risk assessment | Check likelihood, severity and priority against reviewed values. | Pin the accepted values and ordering for each variant. |
| Protective measures | Check control and rationale separately. | Resolve each option against the pinned hazard. |
| Reassessment | Check changed hazards, revised risk and controls after the event. | Pin the event and preserve the initial sheet. |
| Planning and worker preparation | Check role, procedure, resources and instruction separately. | The traced score lacks this area. PPE alone cannot establish these answers. |
| Emergency preparedness | Check equipment, route, assembly and headcount separately. | The traced score lacks this area. Capture applicable event decisions. |
| Documentation and inspection | Check required records and inspection responses separately. | The trace contains record activity. Opening a record cannot establish a correct decision. |

The current Hot Work v6 definition also covers only the first four areas. Preserve historical grades. Review applicability and essential flags separately for both cases before publication.

The synthetic example designates initial edge_bay identification as essential solely for testing. Five of six hazards are initially recorded. Reassessment includes all six. The aggregate test assumes correct recorded answers and complete performance in the final three areas to isolate the gate. Ratings 3, 3, 3, 4, 4, 4, 4 give 25/7 and a failed outcome. This is a scoring test, not validation of the placeholder answers or an accepted API request. Expert review and LIG-89 remain open.
## Implementation and verification on 23 December 2026

Local working trees started at API 806f464, mobile 6955603 and web 4981b84. Changes are uncommitted. No phone install, Neon operation or deployment was performed.

- API formatting passed. All 63 tests passed on isolated PostgreSQL 16.16. Tests cover a stale device after draft recovery, another learner, a forced assessment insert failure, duplicate delivery, changed evidence, and server scoring independent of a false client pass. A prerequisite migration lacked a statement terminator for generated SQL. After fixing it, the complete SQL ran against a populated test database. Replaying it and the seed retained one existing module and one synthetic module, rubric and scenario.
- Synthetic setup, draft writes and grading are restricted to Testing or Development. Seed rows require safetyfirst_test or an explicitly opted-in safetyfirst_dev database. No reviewed content was published.
- The shared uploader uses hirac-checkpoints.sqlite for Hot Work and simulation-practice-v1.sqlite for Work at Height so each case can commit evidence and queue rows together. Do not backfill old practice. Pre-field scene completions keep their local evidence reference and version-unavailable status. The format 3 development checkpoint carries the approved synthetic contract. The format 4 local reference cannot be sent as format 3.
- Godot 4.7 import and 44 GdUnit cases passed. The 16 targeted scripts passed, including case rotation under the existing four-hazard override. A separate two-process check saved a claimed synthetic entry, reopened the immutable evidence, rejected a second claim and saved one simulated matching confirmation. This is not a phone force-stop or a live API round trip.
- Android Auth Debug export and signature verification succeeded. Local APK SHA-256 is C37327A7ED98B7A04929C8C47173E98CA7E5D1789C2547C2634B5EF9BB441517. The Godot replay test also checks integer JSON fields after loading the fixture from disk. This is a simulated transport test.
- Web passed 94 tests, lint, typecheck and build. Metrics come from the full learner history. Browser layout and live cache isolation still need verification.
- The earlier authorized phone reset cleared 25 practice rows, 2 backup rows and 20 photo directories. Checkpoints and queue counts were zero before and after. An offline restart and reconnect showed zero local attempts. Secure storage was excluded. No saved session entries or cached owner were found after reconnect. Same-account verification remains open.

## Remaining integration

The authored scene still needs actual planning, emergency and inspection choice capture, reviewed mappings for each variant, separate guided and independent launches, and the learner-facing recovery flow. The versioned draft client and provisional scoring path have been exercised with synthetic data only. No missing learner responses are supplied automatically. Recheck signed-in device flows, development deployment, browser behavior and LIG-89 before release.

## Field practice preview

The private endpoint GET /api/attempts/hirac/rubric/work_at_height requires an active learner. It returns the seven areas, 31 criteria, essential conditions and thresholds from the unpublished wah_field_1 row. The field checklist is a review draft. It is independent of the synthetic scoring fixture.

For the shared development database, apply the reviewed EF migration script with safetyfirst.height_preview set to on in the migration transaction only. The production deployment must leave this option unset. Both hosted services run production containers, so the field endpoints check the explicitly seeded unpublished draft. A database without the draft has no field uploads. The synthetic grader still requires the Development or Testing environment.

New format 5 checkpoints use POST /api/attempts/hirac with wah_site_1, wah_change_1, wah_field_1 and mode practice. Save the assigned variants, event, initial and revised worksheets, first file answers where available and both release decisions. Do not send photos, filesystem paths, account IDs or local scores. A confirmed practice receipt proves persistence only. These attempts have no grade, do not establish a baseline, cannot act as guided prerequisites and do not enter teacher submissions.

Deploy API before the mobile update. Roll back the service image first if needed. Keep attempts, their snapshots and referenced drafts intact. Do not roll back the draft migration across live evidence. A prior service can keep returning unsupported version until restored. Local evidence must remain queued.
