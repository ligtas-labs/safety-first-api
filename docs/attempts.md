# Private practice history

Use a student bearer token. Sync confirms practice only. It never submits evidence to a class. Practice feedback cannot establish certification or site competence.

| Operation | Contract |
| --- | --- |
| POST /api/attempts/hirac | Upload a client UUID, device UUID, nullable retryOfClientAttemptId, pinned case, reassessment and rubric version IDs, startedAt, completedAt and worksheets. First acceptance and identical replays return 200 with attemptId, clientAttemptId and assessment. |
| GET /api/attempts/hirac/{clientAttemptId} | Recover that confirmation using the client UUID. |
| GET /api/attempts?offset=0&limit=10 | Return items, total, offset and limit. Offset is a nonnegative Int32. Limit is 1–50. Sort completedAt descending, then attemptId descending. Past the end returns empty items. |
| GET /api/attempts/{attemptId} | Use the server UUID. Return the same summary fields plus worksheets and assessment from the saved event. |

Summary fields are attemptId, clientAttemptId, moduleCode, moduleTitle, scenarioVariantCode, scenarioVersionNo, kind, retryOfId, startedAt, completedAt, receivedAt, overallRating and passOrRetry. The first two times describe device activity. The server records receivedAt. Use the stored pass or retry verdict. The assessment retains snake_case keys, including area_ratings, unmet_conditions and items.

A corrective_retry points to its immediate parent using the server UUID in retryOfId. The upload accepts an initial attempt or a corrective retry. History also displays independent_check records created separately.

## Failure handling

- 401 requires sign-in. 403 requires eligible student access. A missing or foreign attempt returns 404.
- 400 covers invalid evidence or pagination. Out-of-bounds paging returns invalid_pagination. Malformed binding can return validation problem details.
- 409 attempt_payload_conflict means the same learner and client UUID already have different evidence. Preserve both records for investigation. Never overwrite the confirmed attempt. Other conflicts are unsupported_hirac_version, hirac_version_unavailable and retry_parent_unavailable.
- 413 rejects oversized uploads. The upload limit is 65,536 bytes. Respect Retry-After on 429.
- 500 attempt_evidence_unavailable means the saved detail snapshot is missing, duplicated or malformed. Never regrade it in the browser.

## Disposable content and the production gate

The SeedSyntheticHotWorkV6 migration defaults to no inserts. ApiTestHost opts in on its isolated PostgreSQL connection. For a fresh disposable local database named safetyfirst_dev, include `Options=-c safetyfirst.synthetic_hot_work=on` in the migration connection string before the first migration run. The fixture URL is synthetic. No package download or expert review is implied. EF records a migration even when the option is absent. Use a fresh disposable database for a new test run.

Do not enable the option on a shared or production database. Unseeded environments return hirac_version_unavailable on new uploads. Keep release blocked until the reviewed package, checksum, rubric and approval record are available and scoring verifies seven areas and all essential requirements. Publish with a separate reviewed migration. Rolling back application code must preserve existing reference rows, attempts and assessments.
