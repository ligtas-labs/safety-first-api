<div align="center">

# Safety First API

[![ASP.NET Core 10](https://img.shields.io/badge/ASP.NET_Core-10-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/apps/aspnet)
[![PostgreSQL Neon](https://img.shields.io/badge/PostgreSQL-Neon-4169E1?style=for-the-badge&logo=postgresql&logoColor=white)](https://neon.com/)
[![Docker image](https://img.shields.io/badge/Docker-image-2496ED?style=for-the-badge&logo=docker&logoColor=white)](https://www.docker.com/)
[![pnpm 10.25](https://img.shields.io/badge/pnpm-10.25-F69220?style=for-the-badge&logo=pnpm&logoColor=white)](https://pnpm.io/)

</div>

[About](#about) · [Local development](#local-development) · [Configuration](#configuration) · [Testing](#testing) · [Repository layout](#repository-layout) · [Deployment](#deployment) · [Contributing](#contributing)

## About

Safety First API is the ASP.NET Core backend for the web and Android apps. The current foundation exposes PostgreSQL readiness and development API documentation. Authentication, classrooms and assessment persistence are planned.

| Area | Stack |
| --- | --- |
| API | .NET 10, ASP.NET Core controllers and C# |
| API documentation | ASP.NET Core OpenAPI and Scalar |
| Readiness database | PostgreSQL (Neon), accessed via Npgsql |
| Delivery and Git hooks | Docker, GitHub Actions, pnpm, Husky and Commitlint |

## Local development

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download), [Node.js 24](https://nodejs.org/) and [Git](https://git-scm.com/). Install pnpm for Git hooks with `npm install --global pnpm@10.25.0`.

```sh
git clone https://github.com/ligtas-labs/safety-first-api.git
cd safety-first-api
pnpm install --frozen-lockfile
dotnet restore SafetyFirst.slnx --locked-mode
dotnet build SafetyFirst.slnx
dotnet run --project src/SafetyFirst.Api --launch-profile http
```

| Local endpoint | Purpose |
| --- | --- |
| `http://localhost:5299/scalar/v1` | Interactive API reference in Development |
| `http://localhost:5299/openapi/v1.json` | OpenAPI document in Development |
| `http://localhost:5299/health/ready` | Database readiness probe |

## Configuration

| Setting | Purpose |
| --- | --- |
| `ConnectionStrings__DefaultConnection` | Set this process environment variable to a disposable PostgreSQL connection string for readiness checks. |
| `DATABASE_URL` | Pooled Neon URL for the API and readiness check when `ConnectionStrings__DefaultConnection` is unset. |
| `DATABASE_URL_UNPOOLED` | Direct Neon URL for EF Core design-time commands and migrations. |

Keep connection values out of source and logs. Use separate database credentials per environment. The HTTP launch profile sets the Development environment.

To link a local checkout, run `neon link --no-config` and select the intended project and branch. For manual setup, copy [`.env.example`](.env.example) to `.env.local` and fill in both URLs from Neon Console. The API reads the ignored `.env.local` or `.env` file. From the repository root, use `dotnet run --project src/SafetyFirst.Api --no-launch-profile -- --postgres-version` to verify the configured runtime connection. Run `dotnet tool restore` before using `dotnet ef`.

For schema changes, see the [EF Core migrations guide](docs/migrations.md).

## Testing

Run the xUnit suite from the repository root.

```sh
dotnet test SafetyFirst.slnx
```

To verify a Release build, run:

```sh
dotnet build SafetyFirst.slnx -c Release
dotnet test SafetyFirst.slnx -c Release --no-build
```

### Watch the API and tests

Open two terminals in the repository root. In the first terminal, start the API with hot reload.

```sh
dotnet watch --project src/SafetyFirst.Api/SafetyFirst.Api.csproj run --launch-profile http
```

In the second terminal, start the test watcher to rerun the xUnit suite when code changes.

```sh
dotnet watch --project tests/SafetyFirst.Api.Tests/SafetyFirst.Api.Tests.csproj test
```

The readiness unit tests and the HTTP `503` test run without a separate API server or PostgreSQL. Press `Ctrl+C` in either terminal to stop its watcher.

### Run readiness tests with disposable PostgreSQL

The default suite reports the PostgreSQL-backed `200` case as skipped. To run it, start Docker in Linux container mode and paste this PowerShell block from the repository root. It creates a fresh PostgreSQL 16 container on a dynamic loopback port and removes it when the suite finishes.

```powershell
$container = docker run --rm -d -p '127.0.0.1::5432' -e POSTGRES_DB=safetyfirst_test -e POSTGRES_USER=safetyfirst_test -e POSTGRES_PASSWORD=safetyfirst_test postgres:16
if ($LASTEXITCODE -ne 0) { throw 'Could not start test PostgreSQL.' }

$previousPort = $env:SAFETYFIRST_TEST_POSTGRES_PORT
try {
    $deadline = (Get-Date).AddSeconds(30)
    do {
        docker exec $container pg_isready -h 127.0.0.1 -U safetyfirst_test -d safetyfirst_test | Out-Null
        if ($LASTEXITCODE -eq 0) { break }
        if ((Get-Date) -ge $deadline) { throw 'Test PostgreSQL did not become ready.' }
        Start-Sleep -Seconds 1
    } while ($true)

    $binding = docker port $container 5432/tcp
    if ($LASTEXITCODE -ne 0 -or $binding -notmatch '^127\.0\.0\.1:(\d+)$') {
        throw 'Could not determine the test PostgreSQL port.'
    }
    $env:SAFETYFIRST_TEST_POSTGRES_PORT = $Matches[1]
    dotnet test SafetyFirst.slnx
    if ($LASTEXITCODE -ne 0) { throw 'The test suite failed.' }
} finally {
    $env:SAFETYFIRST_TEST_POSTGRES_PORT = $previousPort
    docker stop $container | Out-Null
}
```

The HTTP tests start an in-memory ASP.NET Core host with isolated configuration. The PostgreSQL test uses only the explicit loopback port and fixed synthetic database credentials. It opens a connection without creating or modifying data.

### Check the running API

With the API running on the `http` launch profile, check readiness from another terminal.

```powershell
curl.exe -i http://localhost:5299/health/ready
```

Expect HTTP 503 when the database is unconfigured or unreachable and HTTP 200 when the configured test PostgreSQL database is reachable. For new behavior, follow [the test-first workflow](CONTRIBUTING.md#test-driven-development).

See [xUnit starter templates](docs/testing-templates.md) for examples to copy when adding controller unit tests or HTTP integration tests.

## Repository layout

| Path | Purpose |
| --- | --- |
| `SafetyFirst.slnx` | .NET solution |
| `src/SafetyFirst.Api/Program.cs` | Service registration and routing |
| `src/SafetyFirst.Api/Features/Health/` | PostgreSQL readiness endpoint |
| `src/SafetyFirst.Api/Properties/launchSettings.json` | Local launch profiles |
| `deploy/` and `.github/workflows/` | Compose, Caddy, release script and CI |
| `docs/` | Product requirements, design and deployment runbook |

The solution currently has one API project organized by feature. See the [maintainable .NET solution structure reference](https://dev.to/mashrulhaque/how-to-design-a-maintainable-net-solution-structure-for-growing-teams-284n) for dependency direction as the solution grows.

## Deployment

Build the image locally with `docker build -t safety-first-api:local .`. The API and web run as Docker images on the Ubuntu VPS behind Caddy. The API uses Neon PostgreSQL. See the [deployment runbook](docs/deployment.md) for configuration, release verification and rollback.

## Contributing

Read [CONTRIBUTING.md](CONTRIBUTING.md) for the Linear issue workflow, testing expectations and PR checklist. For agent-assisted work, use [AGENTS.md](AGENTS.md) and the [optional skills instructions](CONTRIBUTING.md#optional-agent-skills).

## Project links

[Web](https://github.com/ligtas-labs/safety-first-web) · [API](https://github.com/ligtas-labs/safety-first-api) · [Mobile](https://github.com/ligtas-labs/safety-first-mobile) · [Linear handbook](https://linear.app/ligtas-labs/document/developer-handbook-api-2efbc528f877)

[Product requirements](docs/PRD.md) · [Technical design](docs/DESIGN.md) · [Contributing](CONTRIBUTING.md) · [Agent instructions](AGENTS.md)

## Deployed API reference

Scalar and OpenAPI are enabled automatically in local Development. In
Production they are disabled by default. To publish both endpoints, install
the updated `deploy/compose.yaml` and set `API_DOCS_ENABLED=true` in
`/opt/safety-first/.env`. Release an API image that supports
`ApiDocs:Enabled`, then install, validate, and reload the updated Caddy
configuration.

Verify HTTP 200 from both endpoints after deployment.

- [Scalar API reference](https://safety-first-api.michaelconstantino.dev/scalar/v1)
- [OpenAPI document](https://safety-first-api.michaelconstantino.dev/openapi/v1.json)

To disable the endpoints, set `API_DOCS_ENABLED=false` and recreate the API
container.

## Accounts and organizations

Configure the API with the public Neon Auth base URL for its own database branch and the exact web origin (see .env.example). The web build accepts VITE_NEON_AUTH_URL and VITE_API_BASE_URL. The API accepts a short-lived Ed25519 bearer token obtained from the Neon session. It checks the signature against branch JWKS and requires the auth origin as issuer and audience. Email verification is required for account access.

GET /api/account returns needsOnboarding for a verified, unknown subject. GET /api/account/organizations lists selectable organizations. POST /api/account/student takes organizationId and displayName. Retries with the same subject and organization return the same active account. PATCH /api/account accepts only displayName.

Provision teachers operationally. Create and verify the person in the intended Neon Auth environment. With an authorized database operator, insert a users row with a new application UUID, their confirmed email and display name, role teacher, and the exact verified Neon subject. Verify the subject directly against that environment. Resolve existing email or subject collisions explicitly. An invitation grants organization membership to an existing teacher. It never changes an account role.

POST /api/organization creates an organization and its manager membership atomically. Use PATCH /api/organization and GET /api/organization/directory as that manager. POST /api/organization/invitations takes an email and uses Resend with the server-side RESEND_API_KEY and RESEND_FROM_EMAIL. The web invitation link carries the token in the fragment. POST /api/organization/invitations/accept takes that token. Invitations expire after three days. Configure and test email delivery separately in each environment.

To edit invitation email styling in Resend, create a template from [invitation.html](docs/email/invitation.html). Add `ORGANIZATION_NAME`, `INVITATION_ROLE`, and `INVITATION_URL` as text variables. Publish the template, copy its ID to `RESEND_INVITATION_TEMPLATE_ID`, and restart the API. Keep `cid:safety-first-logo` in the image source to use the attached Safety First icon. An empty template ID uses the built-in email. Verification emails use their existing layout.


Create a course with POST /api/courses (non-blank title, optional code), then create a class offering with POST /api/classes (courseId, startsOn, endsOn, optional stubCode). A nonblank stub code is unique within its course, including archived offerings. Stub codes are trimmed and normalized to uppercase. Create and edit return 409 when the code is already in use. Class titles are read from the linked course. The owning teacher can issue or renew a code with POST /api/classes/{classId}/join-code or replace it with ?replace=true. A replaced or expired code cannot be used. A class must remain active for its code to work.

GET /api/courses/catalog?offset=0&limit=10 returns the teacher catalog page as items, total, offset, and limit. Offsets are zero-based, and limit accepts 1 to 50. Search matches course title or code. Use activity=with-classes or activity=without-classes to filter by your active offerings. The sort parameter accepts title, code, or classes, and direction accepts asc or desc. Matching records are counted before pagination. Each item includes the caller's active class count for that course. GET /api/courses remains the unpaginated lookup used for course navigation.

The catalog shows published courses by default. Organization managers can request unpublished courses with GET /api/courses/catalog?unpublished=true. Search, sorting, and totals apply to the selected publication state. The navigation lookup can include unpublished courses with GET /api/courses?includeUnpublished=true for managers.

Only managers of the owning organization may POST /api/courses/{courseId}/publish or /unpublish. Both return 204 on success. Unpublish returns 409 while any linked class is active. An unpublished course stays linked to its historical classes. It must be published before editing its details, creating a class under it, or republishing a linked class. Class creation rejects an unpublished course with 400, and class republication returns 409. Approved students retain read-only access to archived classes.

Organization managers can update a shared course with PATCH /api/courses/{courseId}. Send a non-blank title and an optional code. An empty or omitted code clears the existing code. The course and its linked class offerings retain their IDs, and the updated title appears in class lists. A duplicate code returns 409.

Students submit a code with POST /api/classes/join. Codes are case-insensitive. Invalid, expired, or out-of-organization codes return 400 with an error on Code. Retrying a valid code returns pending or approved for an existing active request or membership. A denied or revoked student can submit the current code to reopen the request as pending. The teacher must approve it before access is restored.

GET /api/classes returns each student's own enrollment statuses, or the owning teacher's roster and pending requests. Add ?enrolledOnly=true for approved student enrollments only. Teachers can POST to /api/classes/{classId}/enrollments/{enrollmentId}/approve, /deny, or /revoke. Approve and deny act on pending requests. Revoke acts on approved enrollments. These operations return 204 on success, 403 for ineligible callers, 404 for inaccessible or missing records, and 409 if the enrollment no longer has the expected status. The same contracts are available in Scalar.

Use PATCH /api/classes/{classId} to edit an active offering. Send startsOn and endsOn together to change the schedule, and send stubCode to change the stub code. Omitted fields keep their existing values. An empty stubCode clears it.

Use GET /api/classes?archived=true to read archived offerings. Legacy classes without a course appear here as read-only records and cannot accept joins or be republished. Owners and previously approved students can see details. Owners can republish with POST /api/classes/{classId}/republish and a JSON body. Include endsOn when the existing end date has passed.

The additive AddOrganizations migration leaves existing classes unmapped. Before exposing legacy classes, an operator must confirm their organization, the teacher's membership, and student enrollment mappings. Set the class organization only after that review. Migration execution on shared databases is a separate rollout step.

For Android, configure AndroidOAuth__Resource and AndroidOAuth__ClientId for the branch's public PKCE client. A native access token uses the full OAuth issuer, the API resource audience and the registered client ID. The API obtains verified email from that issuer's userinfo endpoint and matches its subject before resolving the Safety First account.

Sign-out is local to the client. Web clears the Neon session and account query cache. Android clears the encrypted session before attempting to revoke the refresh token. A signed-out client gets HTTP 401 from protected routes. A previously issued web bearer can remain valid until it expires. Native requests also require the provider to accept that bearer at its userinfo endpoint. An expired or otherwise rejected credential requires a fresh sign-in.

Run recovery on the same Neon Auth branch as the original sign-in. After using a reset link, sign in again and compare the `GET /api/account` ID with the previous profile. The API resolves the same verified Neon subject to the same Safety First UUID. Keep test emails and reset links in the authorized test mailbox.

For a coordinated release, verify the API and the matching Neon Auth configuration first. Then activate the web build with the same branch and API values, confirm the Android App Links association, and test the exported Android build against those endpoints. Use synthetic student and teacher accounts for the live smoke check.

### Organization onboarding and branded email

Set `PlatformAdministration__SuperadminSubjects__0` to the first platform superadmin’s verified Neon Auth subject. Additional entries use consecutive numeric suffixes. The value belongs in the API runtime configuration.

Set `WebOrigin` to the HTTPS web deployment and configure `RESEND_API_KEY` and `RESEND_FROM_EMAIL`. The sender must be verified in Resend. The web deployment serves the email logo at `/safety-first-icon.png`.

After deploying the API and web to development, register `https://<api-host>/api/auth/email-webhook` with the development Neon Auth instance and subscribe to `send.otp` and `send.magic_link`. Send a verification message and a password reset to a test mailbox and verify delivery before configuring any other branch. Neon replaces default delivery for subscribed events. See the [Neon Auth webhook guide](https://neon.com/docs/auth/guides/webhooks).
