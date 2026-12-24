# Run Safety First locally

Use PowerShell in three terminals. Install .NET 10, Node.js 24, pnpm 10.25, Godot 4.7, and Git. For Android exports, also install the matching Godot Android export templates, an Android SDK with platform 36, and a JDK supported by the Godot Android Gradle template. Configure the Java and Android SDK paths in Godot Editor Settings.

## API and database

1. In Neon, select a development or disposable branch. Use the database and Neon Auth endpoint from the same branch.
2. In the API repository, copy `.env.example` to `.env.local` and enter the branch values. Use the pooled URL in `DATABASE_URL` and direct URL in `DATABASE_URL_UNPOOLED`. Set `NEON_AUTH_BASE_URL` to the public Auth base URL and `WebOrigin` to `http://localhost:5173`. The Resend values are needed for real teacher invitations, which require an HTTPS web origin. The `AndroidOAuth__Resource` and `AndroidOAuth__ClientId` values are needed for native OAuth and must match the registered client.
3. Restore and start the API.

```powershell
Set-Location C:/Github/safety-first-api
pnpm install --frozen-lockfile
dotnet tool restore
dotnet restore SafetyFirst.slnx --locked-mode
dotnet run --project src/SafetyFirst.Api --launch-profile http
```

Open [local Scalar](http://localhost:5299/scalar/v1) and try `GET /health/ready`. A healthy configured database returns `200`; a missing or unreachable database returns `503`. The [OpenAPI JSON](http://localhost:5299/openapi/v1.json) uses the docs origin for requests.

For a new disposable database, stop the API and apply migrations only after verifying that `DATABASE_URL_UNPOOLED` points to that disposable branch.

```powershell
dotnet ef database update --project src/SafetyFirst.Api --startup-project src/SafetyFirst.Api
dotnet test SafetyFirst.slnx -c Release
```

Set `SAFETYFIRST_TEST_POSTGRES_PORT` to the port of a disposable local PostgreSQL test instance to run database integration tests. The fixture expects a database, username and password of `safetyfirst_test` on loopback.

## Hot-work assessment synchronization

`POST /api/attempts/hirac` accepts both submitted worksheets from an active, verified student account. Mobile sends the client attempt ID, installation ID, optional retry parent, case and rubric versions, timestamps, and the identified hazards, priority order and answers for each stage. Read the saved confirmation with `GET /api/attempts/hirac/{clientAttemptId}`.

The current server bundles `hot_work_v6.json`, exported from the Godot case and rubric by `tests/export_hot_work_contract.gd` in the Mobile repository. The endpoint resolves it within module `hot_work` to the published scenario with variant code `hot_work`, version `6`, and a published rubric with version label `hot_work_rubric_v1`. The deployment database needs those published content records before accepting attempts. The endpoint responds with `hirac_version_unavailable` until the expected records are available.

The PostgreSQL test host opts into the synthetic migration on a fresh disposable database. Corrective retries resolve to the original attempt even when the mobile checkpoint points to an earlier retry. It covers concurrent retries of the same request, conflicts, corrective retry ancestry and owner-only retrieval. Use the focused suite with `dotnet test SafetyFirst.slnx -c Release --filter FullyQualifiedName~Hirac`.

## Web

Create `C:/Github/safety-first-web/.env.local` with the following settings. Replace the placeholder with the same public Neon Auth URL used by the API.

```dotenv
VITE_API_BASE_URL=http://localhost:5299
VITE_NEON_AUTH_URL=<public Neon Auth base URL>
```

Enable localhost in the selected development Neon Auth branch. Run the web app.

```powershell
Set-Location C:/Github/safety-first-web
pnpm install --frozen-lockfile
pnpm dev --host localhost --port 5173 --strictPort
```

Open [the local web app](http://localhost:5173). Run `pnpm test`, `pnpm typecheck`, and `pnpm build` for verification.

## Godot and Android

```powershell
Set-Location C:/Github/safety-first-mobile
pnpm install --frozen-lockfile
godot --headless --path . --import
godot --headless --path . --script tests/student_account_test.gd
godot --headless --path . --script tests/browser_handoff_test.gd
godot --editor --path .
```

The editor tests use synthetic responses. For an Android build, set `JAVA_HOME` and `ANDROID_HOME` to your JDK and SDK paths, then build the native bridge and APK.

```powershell
./addons/android_auth/native/build.ps1 -JavaHome $env:JAVA_HOME -AndroidJar "$env:ANDROID_HOME/platforms/android-36/android.jar"
godot --headless --path . --install-android-build-template --export-debug "Android Auth Debug" "$env:TEMP/safety-first-auth-debug.apk"
adb install -r "$env:TEMP/safety-first-auth-debug.apk"
```

The stock Android debug preset uses the configured HTTPS URLs in `scripts/student_account.gd` and the App Link manifest. To test against a different environment, align the registered Android OAuth client, API resource, callback URL, manifest host, and that site's `assetlinks.json` signing fingerprint. A phone cannot use your PC's localhost as its API. Keep any development secrets outside source control.
