# Student Fee & Due Ledger

A web application for managing training-institute branches, programs, course
fees, student enrollment, fee payments, payment reversals, receipts, and daily
collection reports.

The backend includes the PostgreSQL schema and APIs for branch/program/course
setup, enrollment, student balances, payments, reversals, receipts, and daily
collection reports. The React frontend provides separate **Branches** and
**Programs & Courses** pages alongside the cashier screens.

## Technology

- Backend: C# / ASP.NET Core Web API on .NET 10
- Frontend: React 19, TypeScript, and Vite
- Database: PostgreSQL, managed with EF Core Code First migrations
- Cache: Redis for branch and program lists (optional when running on the host)

## Prerequisites

- Docker Desktop or Docker Engine with Docker Compose v2 for the containerized setup.
- For running services directly on the host: .NET 10 SDK, Node.js 20.19+ or 22.12+ with npm, and PostgreSQL.
- Node.js and k6 (needed for the local or staging payment API load test)

## Run the full project with Docker Compose

Docker Compose starts PostgreSQL and Redis, applies database migrations, and
runs the API and frontend. For this workflow, Docker is the only application
that needs to be installed on the host. The first run downloads the base images
and restores the .NET and npm dependencies, so an internet connection is required.

From the repository root:

```bash
docker compose up
```

Open the frontend at <http://localhost:5173>. The API is also available at
<http://localhost:8080>, and its health endpoint is
<http://localhost:8080/health>. PostgreSQL and Redis are available only to the
containers on their private Compose network; neither is published to a host port.

PostgreSQL stores its files in the named Docker volume
`student_fee_ledger_postgres_data`. Stop and remove the containers with
`docker compose down`, then run `docker compose up` again to continue using the
same data. **Do not use `docker compose down --volumes`** unless you intend to
delete the database volume and all data in it. The default database password
is for local development only. Set `POSTGRES_PASSWORD` in the shell before
the first startup if you need to override it; changing this variable after
PostgreSQL has initialized its volume does not rotate the database user's
password. Do not expose this setup as a production service.

The Compose database is separate from any PostgreSQL installation or database
already on the host. Existing host database contents are not imported
automatically. The Docker volume persists data on this machine, but it is not
a backup; back it up separately if the data matters.

After changing source files, rebuild the images with:

```bash
docker compose up --build
```

To run the stack in the background, use `docker compose up -d`; view its
status and logs with `docker compose ps` and `docker compose logs -f`.

### Optional demo data

For a disposable walkthrough, run:

```bash
docker compose --profile demo up
```

This applies migrations, inserts fictional example records, then starts the
API and frontend. The demo includes a branch, a program and courses, two
students, and example payments including a reversal. It uses invented names
and placeholder mobile numbers; it contains no real student or payment data.
The seeder runs once per database and does not change its records on later
starts. The normal `docker compose up` command does not add demo records to a
new database. To stop the demo stack while keeping its database, use
`docker compose --profile demo down`.

> **Warning:** Use the demo profile only with a disposable demo database. It
> adds fictional records to the Compose database, including when that database
> already contains data. Do not enable it for a database you intend to use
> permanently or for production.

The recommended workflow is to use demo data first to explore and test the
project. When you are ready to use the app with your own records in a clean
database, first make sure you no longer need **any** data in the Docker
database, then run:

```bash
docker compose --profile demo down --volumes
docker compose up -d
```

The first command permanently deletes the PostgreSQL volume, including demo
records and any other records you added. The second recreates the database
schema and starts the app without demo data, ready for you to enter your own
records. Afterward, use `docker compose down` (without `--volumes`) to stop the
app while preserving your data. Never use `--volumes` to reset a database you
intend to keep.

### Redis catalog cache

Redis avoids repeatedly querying PostgreSQL for the branch and program lists
used by the UI. This is a targeted optimization, not a measured performance
claim. PostgreSQL remains the source of truth.

- `GET /branches` caches the branch list; creating a branch invalidates it.
- `GET /programs` caches programs and their current course fees; creating a
  program or changing a course fee invalidates it.
- On a cache miss, the API reads PostgreSQL, saves the result in Redis for up
  to 30 seconds, and returns it. On a hit, it returns the cached list. An
  invalidation version prevents an older in-flight query from repopulating a
  list after it has been invalidated.
- Student ledgers, balances, payments, receipts, reports, and individual
  branch or program lookups are not cached. Payment validation always uses
  PostgreSQL. Enrollment also reads current fees from PostgreSQL, so a briefly
  stale cached course fee is never used as the enrolled fee.
- If Redis is unavailable, the API logs a warning and reads PostgreSQL instead.
  A database update and cache invalidation are not one transaction: an outage,
  a process stopping between them, or direct database changes may leave a
  catalog list stale until its short expiry. Redis itself has no persistent
  volume; losing it does not delete the PostgreSQL data.

Compose configures Redis automatically. For host-only development, caching is
disabled unless you have a separate Redis server and set this variable before
starting the backend:

```powershell
$env:ConnectionStrings__Redis = "localhost:6379"
```

Use separate Redis instances or set `Redis__KeyPrefix` to a distinct value for
each database/environment; sharing cache keys between different databases
would mix their catalog data. Redis in Compose has no authentication and is
intended only for local development. Do not expose it or use this Compose
configuration for production.

## Run locally (Windows PowerShell)

### Backend

From the repository root:

```powershell
dotnet restore .\backend\backend.csproj
dotnet tool restore
$env:ConnectionStrings__DefaultConnection = "Host=localhost;Port=5432;Database=student_fee_ledger;Username=postgres;Password=YOUR_POSTGRES_PASSWORD"
dotnet ef database update --project .\backend\backend.csproj
dotnet run --project .\backend\backend.csproj --launch-profile http
```

Create the empty `student_fee_ledger` database in PostgreSQL first. Replace
`YOUR_POSTGRES_PASSWORD` with your local password. The environment variable
applies only to this PowerShell session; never commit the connection string.

For persistent local development secrets, initialize User Secrets once and set
the connection string there instead:

```powershell
dotnet user-secrets init --project .\backend\backend.csproj
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=student_fee_ledger;Username=postgres;Password=YOUR_POSTGRES_PASSWORD" --project .\backend\backend.csproj
```

The API listens at <http://localhost:8080>. `GET /health` checks database
connectivity and returns HTTP 503 when PostgreSQL is unavailable. OpenAPI is
available in Development at <http://localhost:8080/openapi/v1.json>.

### API endpoints

| Method and route | Purpose |
| --- | --- |
| `POST /branches` | Create a branch and allocate its receipt code. |
| `GET /branches` | List branches. |
| `GET /branches/{branchId}` | Read one branch and support the create response's `Location`. |
| `POST /programs` | Create a program with its initial courses and fees. |
| `GET /programs` | List programs, courses, and current fees. |
| `GET /programs/{programId}` | Read one program and its current catalog. |
| `PATCH /courses/{courseId}` | Change the fee used for future enrollments. |
| `POST /students` | Enroll a student and snapshot selected course fees. |
| `GET /students?page=1&pageSize=50&branchId=...&search=...` | List/search students across branches (or filter by enrollment branch) with active paid totals and due (maximum page size: 100). |
| `GET /students/{studentId}` | Read enrollment totals, due, selected courses, and payment history. |
| `POST /students/{studentId}/payments` | Record a payment at the request's cashier `branchId` and issue that branch's receipt. |
| `GET /payments/{paymentId}` | Read a payment receipt and reversal state. |
| `POST /payments/{paymentId}/reversal` | Reverse a payment with an audit reason and the processing `branchId`. |
| `GET /branches/{branchId}/collections?date=YYYY-MM-DD` | Report receipts collected at the branch and reversals processed there by event date in `Asia/Dhaka`, with gross, reversed, and net totals. |
| `GET /branches/{branchId}/due-report` | Report current enrollment balances at a branch, grouped by program; reversed payments do not reduce due. |

Create operations return `201 Created` with a `Location` header. Validation and
business errors use Problem Details; expected status codes include `400`,
`404`, `409`, and `422` as documented in [DECISIONS.md](DECISIONS.md). Sample
requests for every endpoint are in [backend.http](backend.http). In Development,
the OpenAPI document is available at <http://localhost:8080/openapi/v1.json>.

### Bonus feature 1: Branch due report (completed)

Use `GET /branches/{branchId}/due-report` to view outstanding balances for
students enrolled at a branch, grouped by program. The response includes the
branch total, enrolled-student count, and each program's student count and due.
Balances use the payable amount saved at enrollment minus active payments;
reversed payments do not reduce due. Payments collected at another cashier
branch still reduce the due of the student's enrollment branch.

The report includes programs with enrolled students even when their due is zero.
An existing branch with no enrollments returns zero due and an empty program
list; an unknown branch returns `404 Not Found`. In the frontend, open **Branch
dues** from the navigation or Overview quick action to see the selected branch's
summary and program breakdown.

### Database migrations

The initial schema migration is in `backend/Data/Migrations`. After setting
`ConnectionStrings__DefaultConnection`, apply it with:

```powershell
dotnet tool restore
dotnet ef database update --project .\backend\backend.csproj
```

After changing the EF Core model, create a migration and apply it:

```powershell
dotnet ef migrations add DescribeSchemaChange --project .\backend\backend.csproj --output-dir Data\Migrations
dotnet ef database update --project .\backend\backend.csproj
```

### Frontend

In a second terminal, from the repository root:

```powershell
Set-Location .\frontend
npm.cmd install
npm.cmd run dev
```

Open the local URL printed by Vite (normally <http://localhost:5173>).
Use **Branches** to view and create branches. Use **Programs & Courses** to
create programs and manage course fees for the branch selected in the cashier
branch dropdown. If no branch exists, that page links to **Branches** first.

Run the frontend workflow tests, production build, and lint checks from the
repository root:

```powershell
npm.cmd --prefix .\frontend test
npm.cmd --prefix .\frontend run build
npm.cmd --prefix .\frontend run lint
```

The Vitest and React Testing Library tests exercise branch and program setup,
enrollment validation and fee preview, cross-branch student search and ledger opening, payment and
reversal success/error feedback, collection date selection and retry, and the
branch due summary with error/retry behavior. They mock the API boundary, so
they do not require a running backend or PostgreSQL.

For local development, Vite proxies API requests to `http://localhost:8080`,
so the backend should be running in another terminal. When hosting the
frontend separately, copy `frontend/.env.example` to `frontend/.env` and set
`VITE_API_BASE_URL` to the backend origin. The selected cashier branch is
remembered in the browser; it is workflow context, not authentication. Night
mode is enabled by default, and the theme toggle remembers the cashier's choice.
Student search is performed by the API across all enrollment branches and
pages. Payments and reversals are attributed to the currently selected cashier
branch. Redis is optional when running the backend directly on the host.

## Validation

From the repository root:

```powershell
dotnet build .\backend\backend.csproj
$env:FEE_LEDGER_TEST_CONNECTION_STRING = "Host=localhost;Port=5432;Database=student_fee_ledger_tests;Username=postgres;Password=YOUR_POSTGRES_PASSWORD"
dotnet test .\backend.tests\backend.tests.csproj
npm.cmd --prefix .\frontend test
npm.cmd --prefix .\frontend run build
npm.cmd --prefix .\frontend run lint
```

The backend tests use and clean up records in the dedicated
`student_fee_ledger_tests` database. They apply the project migrations
automatically; do not point this test connection at a development or production
database. The PostgreSQL workflow tests cover fee snapshots, payment limits,
reversals, concurrent ledger updates, receipt allocation, and branch/date-scoped
collection reports. They also include a service-level throughput check that
processes 200 payments for distinct students, with at most eight payment
operations active at once, and requires them to persist with unique receipts
within 60 seconds. The output labels the per-minute figure as an extrapolation
from this short batch, not as sustained throughput. The test calls the payment
service directly, not the HTTP API, so it is a PostgreSQL-backed regression
check rather than a production-capacity guarantee. HTTP integration tests boot
the real ASP.NET pipeline in process and verify
create/read/payment/reversal/report responses, Problem Details, and `Location`
headers. Unit tests cover discount boundaries and HTTP error mapping.

The Redis integration tests are skipped unless `FEE_LEDGER_TEST_REDIS` points
to a disposable Redis instance. They use unique test keys and verify cache
hits, expiry, invalidation, and concurrent invalidation. The API test also
requires the dedicated PostgreSQL test database configured above:

```powershell
$env:FEE_LEDGER_TEST_REDIS = "localhost:6379"
dotnet test .\backend.tests\backend.tests.csproj --filter "FullyQualifiedName~RedisCatalog"
```

To run only tests that do not require PostgreSQL or Redis:

```powershell
dotnet test .\backend.tests\backend.tests.csproj --filter "FullyQualifiedName~FeeCalculatorTests|FullyQualifiedName~LedgerExceptionHandlerTests"
```

To run the payment throughput check by itself and display its short-batch result:

```powershell
dotnet test .\backend.tests\backend.tests.csproj --configuration Release --filter "FullyQualifiedName~ProcessesTwoHundredPaymentsWithinOneMinute" --logger "console;verbosity=detailed"
```

### GitHub Actions CI

The `CI` workflow in `.github/workflows/ci.yml` runs on every push and pull
request. Its backend job starts temporary PostgreSQL 16 and Redis services,
waits for their health checks, and runs the complete test suite against the dedicated
`student_fee_ledger_tests` database. The service uses trust authentication only
inside the isolated, short-lived CI job, so no database password is stored in
the workflow. Never use this authentication mode for a shared or production
database.

The frontend job installs exactly the dependencies recorded in
`frontend/package-lock.json` with `npm ci`, then runs the frontend tests, build,
and lint checks. If a future workflow step needs credentials for an external
service, store them as GitHub Actions secrets and pass them through environment
variables; do not put them in the workflow file.

Both CI jobs upload their test reports as workflow artifacts, even when the
tests fail. The backend report is TRX and the frontend report is JUnit XML;
artifacts are retained for seven days. Open the completed workflow run and
download the `backend-test-results` or `frontend-test-results` artifact to
inspect individual test results. These generated report files are ignored by
Git and are not committed.

#### Default-branch ruleset

The GitHub repository has an active branch ruleset named
`Protect default branch - require CI`, targeting the default branch. It requires
changes to come through a pull request and requires both `Backend tests` and
`Frontend checks` to pass before merging. It also blocks force pushes and
deletion of the protected branch. These safeguards keep unverified changes
from being merged directly into the default branch and preserve its history.

The ruleset also requires an additional approval for unattributed Copilot
pull requests, adding a human review step when a Copilot-created change is not
attributed to a human. It does not require general, team, or Code Owner
approvals, which keeps the assignment's normal solo pull requests unblocked.

This ruleset is configured in GitHub repository settings rather than in the
workflow file. If the repository is recreated or moved, configure an equivalent
ruleset under **Settings → Rules → Rulesets** and ensure its required check
names match the workflow's job names.

## Load testing

The project has two different API load tests:

| Test | Requests | Purpose |
| --- | --- | --- |
| Local read-only test | GET requests to health, catalog, and student endpoints | Exercise read endpoints without changing ledger records |
| Payment write test | POST requests creating payments for synthetic students | Measure payment responses and receipt allocation under concurrent load |

Both create traffic and can slow down the target. The payment test also writes
thousands of records, so use it **only with a disposable database**. Neither
test is a substitute for testing on representative staging infrastructure.

### Optional local read-only API load test

The read-only load-test script exercises `GET /health`, catalog, branch, and
paginated student endpoints. It never creates or changes ledger data, follows
redirects, or sends requests to a non-loopback host. The duration is capped at
60 seconds, concurrency at 25 workers, and request rate at 20 per second.
Start the backend with a local database first, then run this from the repository
root:

```powershell
node .\scripts\load-test.mjs
```

Adjust the bounded run with options such as:

```powershell
node .\scripts\load-test.mjs --duration-seconds 30 --concurrency 10 --requests-per-second 15
```

To include the selected branch's student page and daily collection report,
provide both the branch GUID and the report date:

```powershell
node .\scripts\load-test.mjs --branch-id 00000000-0000-0000-0000-000000000001 --date 2026-12-08
```

The script reports request counts, failures, throughput, and average/p50/p95/max
latency. A non-2xx response or network/timeout failure makes the command exit
with a nonzero status; use the results as a local comparison, not as a
production capacity guarantee.

### Payment API load test: what it measures

This is a **constant-arrival-rate, payment-write HTTP API load test**. k6
schedules 83 `POST /students/{studentId}/payments` requests per second for
60 seconds (4,980 scheduled requests), with a distinct synthetic student per
request and the same collecting branch. It starts with 32 virtual users and
can use up to 64. If all users are busy, scheduled iterations are dropped.

It reports started requests, achieved rate, dropped iterations, HTTP failures,
response checks, status counts, and average/p50/p90/p95/p99/max latency.
For example, p95 is the response time at or below which 95% of the measured
requests completed. A request times out after 10 seconds. The test fails if
any request fails, a payment response check fails, or an arrival is dropped.

Benefits of this test:

- It exercises the real payment HTTP endpoint and database transactions under
  concurrent requests, rather than only testing one payment at a time.
- It highlights slow responses, errors, dropped requests, and possible
  contention around branch receipt allocation.
- Repeating the same workload in a controlled environment helps compare
  changes. Inspect persisted payments and unique receipts separately; the
  HTTP response check alone does not prove database-wide correctness.

This is not a mixed read/write test, a Redis cache benchmark, or proof of
production capacity. The payment write path uses PostgreSQL, not the Redis
catalog cache. The rate, duration, and single-branch scenario are fixed in the
current script; testing lower rates or multiple collecting branches requires
changes to the test setup.

### Run the payment test locally

> **Warning:** The seeder creates 4,980 synthetic students and the test creates
> real payment rows in its target database. Never point either script at your
> normal Compose database, demo database you want to keep, shared database,
> production, or real student records. The API has no authentication; keep
> the test private. The scripts do not remove their records.
>
> The normal Compose file explicitly names its volume
> `student_fee_ledger_postgres_data`. A different Compose project name alone
> does **not** make that volume disposable. The overlay below changes both the
> database and the volume and publishes the API only on loopback.

Run these steps from the repository root in the **same Windows PowerShell
session**. Start Docker Desktop first and install Node.js and k6. Check that
`node --version` and `k6 version` work. The Docker Compose version must support
the `!override` tag. If k6 is installed but not on `PATH`, use its full
executable path instead of `k6` in the commands below. The first build and
database initialization can take time.

1. Create a separate Compose overlay. The checks prevent this example from
   reusing an existing test project, volume, or overlay file:

```powershell
$project = "feeledger-payment-loadtest-local"
$volume = "feeledger-payment-loadtest-local-postgres-data"
$overlay = Join-Path $env:TEMP "feeledger-payment-loadtest-local.yaml"
if (Test-Path -LiteralPath $overlay) { throw "Overlay already exists; inspect it first." }
if (@(docker ps -aq --filter "label=com.docker.compose.project=$project").Count -gt 0) {
    throw "Test project containers already exist; inspect them first."
}
if (@(docker volume ls -q | Where-Object { $_ -eq $volume }).Count -gt 0) {
    throw "Test volume already exists; inspect it first."
}
$overlayText = @'
services:
  postgres:
    environment:
      POSTGRES_DB: student_fee_ledger_load_test
      POSTGRES_PASSWORD: load-test-local-only
  migrate:
    image: feeledger-payment-loadtest-local-migrate
    environment:
      ConnectionStrings__DefaultConnection: "Host=postgres;Port=5432;Database=student_fee_ledger_load_test;Username=postgres;Password=load-test-local-only;GSS Encryption Mode=Disable"
  backend:
    image: feeledger-payment-loadtest-local-backend
    environment:
      ConnectionStrings__DefaultConnection: "Host=postgres;Port=5432;Database=student_fee_ledger_load_test;Username=postgres;Password=load-test-local-only;GSS Encryption Mode=Disable"
    ports: !override
      - "127.0.0.1::8080"
volumes:
  postgres_data:
    name: feeledger-payment-loadtest-local-postgres-data
'@
[System.IO.File]::WriteAllText($overlay, $overlayText)
```

2. Verify the merged configuration, then build and start only the required
   services. Stop if a command fails; do not continue with another API or volume.

```powershell
$config = docker compose -p $project -f .\compose.yaml -f $overlay config --format json | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or $config.volumes.postgres_data.name -ne $volume -or
    $config.services.postgres.environment.POSTGRES_DB -ne "student_fee_ledger_load_test" -or
    $config.services.backend.ports.Count -ne 1 -or
    $config.services.backend.ports[0].host_ip -ne "127.0.0.1") {
    throw "Unexpected test configuration; do not start the workload."
}
docker compose -p $project -f .\compose.yaml -f $overlay up -d --build postgres redis migrate backend
if ($LASTEXITCODE -ne 0) { throw "Test stack did not start; inspect its status and logs." }
```

3. Find the **backend API base URL** and verify the database before creating
   data. The port is chosen automatically and can differ on every run. Do not
   use the frontend URL or add `/health` to the base URL.

```powershell
$address = docker compose -p $project -f .\compose.yaml -f $overlay port backend 8080
if ($LASTEXITCODE -ne 0 -or $address -notmatch '^127\.0\.0\.1:[0-9]+$') {
    throw "Backend is not bound to the expected loopback address."
}
$baseUrl = "http://$address"
Write-Output "API base URL: $baseUrl"
$health = Invoke-RestMethod "$baseUrl/health"
if ($health.status -ne "ok" -or $health.database -ne "connected") {
    throw "API is not ready."
}
$dbContainer = "$project-postgres-1"
$backendContainer = "$project-backend-1"
$mount = @(docker inspect $dbContainer | ConvertFrom-Json)[0].Mounts |
    Where-Object { $_.Destination -eq "/var/lib/postgresql/data" }
$backendEnv = @(docker inspect $backendContainer | ConvertFrom-Json)[0].Config.Env
if ($mount.Name -ne $volume -or
    -not ($backendEnv -match '^ConnectionStrings__DefaultConnection=Host=postgres;Port=5432;Database=student_fee_ledger_load_test;')) {
    throw "Unexpected database mount or backend connection; do not seed."
}
$query = 'SELECT current_database(), (SELECT count(*) FROM "Branches"), (SELECT count(*) FROM "Students"), (SELECT count(*) FROM "Payments");'
$databaseCheck = $query | docker exec -i $dbContainer psql -U postgres -d student_fee_ledger_load_test --no-psqlrc --tuples-only --no-align
if ($LASTEXITCODE -ne 0 -or $databaseCheck.Trim() -ne 'student_fee_ledger_load_test|0|0|0') {
    throw "Test database is not empty or could not be verified."
}
```

The health endpoint confirms connectivity, not isolation by itself; the mount,
connection, and empty-database checks are also necessary. If any check fails,
stop and investigate before continuing.

4. Create a synthetic branch, program, and one-taka course, then seed the
   students. The names and IDs below belong only to this disposable database.
   The variable names say `STAGING` because the same scripts support isolated
   staging; loopback HTTP is also accepted for a disposable local run.

```powershell
$branch = Invoke-RestMethod -Method Post -Uri "$baseUrl/branches" -ContentType "application/json" -Body '{"name":"Load Test Branch"}'
$programBody = @{
    branchId = $branch.id
    name = "Load Test Program"
    courses = @(@{ name = "Load Test Course"; currentFee = 1 })
} | ConvertTo-Json -Depth 5 -Compress
$program = Invoke-RestMethod -Method Post -Uri "$baseUrl/programs" -ContentType "application/json" -Body $programBody
if (-not $branch.id -or -not $program.id -or -not $program.courses[0].id) {
    throw "Synthetic catalog creation failed."
}
$run = Get-Date -Format "yyyyMMdd-HHmmss"
$env:FEE_LEDGER_LOAD_TEST_ENVIRONMENT = "isolated-staging"
$env:FEE_LEDGER_LOAD_TEST_CONFIRMATION = "I_CONFIRM_ISOLATED_STAGING_ONLY"
$env:FEE_LEDGER_STAGING_API_URL = $baseUrl
$env:FEE_LEDGER_STAGING_API_APPROVED_HOST = ([uri]$baseUrl).Authority
$env:FEE_LEDGER_STAGING_BRANCH_ID = $branch.id
$env:FEE_LEDGER_STAGING_PROGRAM_ID = $program.id
$env:FEE_LEDGER_STAGING_COURSE_ID = $program.courses[0].id
$env:FEE_LEDGER_LOAD_TEST_FIXTURES_FILE = ".\load-test-results\payment-fixtures-local-$run.json"
$env:FEE_LEDGER_LOAD_TEST_REPORT_FILE = ".\load-test-results\payment-api-load-summary-local-$run.json"
node .\scripts\seed-payment-load-fixtures.mjs
if ($LASTEXITCODE -ne 0) { throw "Seeding failed; partial synthetic data may remain. Reset the disposable database before retrying." }
$env:FEE_LEDGER_LOAD_TEST_FIXTURES_FILE = (Resolve-Path $env:FEE_LEDGER_LOAD_TEST_FIXTURES_FILE).Path
```

Seeding is outside the measured 60-second run. It uses up to four concurrent
requests and creates one student per scheduled payment.

5. Run the test. The generated JSON reports are saved in the Git-ignored
   `load-test-results` directory. A nonzero k6 exit code means the run or a
   threshold failed; it does not mean that no payments were saved.

```powershell
$k6Env = @(
    "FEE_LEDGER_LOAD_TEST_ENVIRONMENT=$env:FEE_LEDGER_LOAD_TEST_ENVIRONMENT",
    "FEE_LEDGER_LOAD_TEST_CONFIRMATION=$env:FEE_LEDGER_LOAD_TEST_CONFIRMATION",
    "FEE_LEDGER_STAGING_API_URL=$env:FEE_LEDGER_STAGING_API_URL",
    "FEE_LEDGER_STAGING_API_APPROVED_HOST=$env:FEE_LEDGER_STAGING_API_APPROVED_HOST",
    "FEE_LEDGER_STAGING_BRANCH_ID=$env:FEE_LEDGER_STAGING_BRANCH_ID",
    "FEE_LEDGER_LOAD_TEST_FIXTURES_FILE=$env:FEE_LEDGER_LOAD_TEST_FIXTURES_FILE",
    "FEE_LEDGER_LOAD_TEST_REPORT_FILE=$env:FEE_LEDGER_LOAD_TEST_REPORT_FILE"
)
$k6Args = @('run', '--summary-export', ".\load-test-results\k6-summary-local-$run.json")
foreach ($entry in $k6Env) { $k6Args += @('--env', $entry) }
$k6Args += '.\scripts\payment-api-load-test.js'
k6 @k6Args
Write-Output "k6 exit code: $LASTEXITCODE"
```

The [database sampler](scripts/sample-payment-load-db.ps1) can collect
additional PostgreSQL activity when configured with access to the disposable
database and `psql`. The overlay above does not publish PostgreSQL to the host,
so using this sampler requires a separate, safely configured connection. Its
aggregate samples do not identify the blocking query or establish a root cause.
Monitor host CPU, memory, and disk separately.

6. Before cleanup, compare committed payments with the response count. A
   client timeout does **not** prove the server failed to commit; never blindly
   retry a real payment.

```powershell
$query = 'SELECT count(*) AS payments, count(DISTINCT "ReceiptNumber") AS unique_receipts FROM "Payments";'
$query | docker exec -i $dbContainer psql -U postgres -d student_fee_ledger_load_test --no-psqlrc --csv
```

When finished, preserve any reports you need. The following deletes **all**
data in the specifically named disposable volume. Use it only with the same
verified overlay and project; do not replace it with ordinary
`docker compose down --volumes`:

```powershell
if ($project -ne "feeledger-payment-loadtest-local" -or
    $volume -ne "feeledger-payment-loadtest-local-postgres-data") {
    throw "Unexpected project or volume; refusing cleanup."
}
$config = docker compose -p $project -f .\compose.yaml -f $overlay config --format json | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or $config.volumes.postgres_data.name -ne $volume) {
    throw "Unexpected volume; refusing cleanup."
}
$volumeInfo = @(docker volume inspect $volume | ConvertFrom-Json)[0]
if ($LASTEXITCODE -ne 0 -or $volumeInfo.Labels.'com.docker.compose.project' -ne $project) {
    throw "Unexpected volume owner; refusing cleanup."
}
docker compose -p $project -f .\compose.yaml -f $overlay down --volumes
if ($LASTEXITCODE -ne 0) { throw "Cleanup failed; inspect the test project." }
Remove-Item -LiteralPath $overlay
```

For another run, repeat from step 1 with a fresh disposable database and new
fixtures. Do not reuse students whose payment may already have been committed.

### Local payment test result: 12 December 2026

One local Docker run used an isolated database, one branch, 4,980 synthetic
students, and the 83 requests/second target for 60 seconds. It reused previously
built backend images. It **failed** the strict test thresholds:

| Metric | Result |
| --- | ---: |
| Scheduled / started | 4,980 / 1,430 |
| Successful HTTP 201 responses | 1,311 |
| Timed-out requests | 119 (8.32% of started requests) |
| Dropped arrivals | 3,550 |
| Reported request rate | 22.62 requests/second, including the completion period |
| Average / p50 latency | 2,749.7 ms / 1,403.8 ms |
| p95 / p99 latency | 9,999.5 ms / 10,000.7 ms |

After the run, PostgreSQL contained 1,315 payments with 1,315 unique receipts:
four more payments than successful responses. A client timeout can occur even
when the payment is committed, so check the ledger before retrying.

**Observations and possible causes to investigate:**

- **Branch-lock contention:** One database snapshot showed 63 sessions waiting
  on the branch-lock query. All test payments used the same collecting branch,
  whose receipt counter is locked inside each payment transaction to prevent
  duplicate receipts. Requests may therefore queue for that lock. The sample
  did not identify how long the lock was held or why, so it does not prove the
  root cause.
- **Local environment:** Docker and database initialization were unusually
  slow. Host CPU, memory, disk, and Docker resource limits were not measured,
  so their effect on the test is unknown.
- **Load-generator limit:** k6 reached its maximum of 64 virtual users while
  requests were still in progress, causing arrivals to be dropped. This
  explains why those arrivals did not start, but does not by itself explain
  why requests remained busy or prove the generator was the original bottleneck.

To investigate, repeat controlled tests at lower and increasing rates and
compare one collecting branch with multiple branches. Collect PostgreSQL
blocking-session and transaction timings along with host and Docker resource
metrics. Changing the virtual-user limit alone would not prove or fix the
underlying problem. Redis was not on this payment-write path, so this result
does not establish that Redis caused the slowdown.

The test database and volume were removed afterward; the ordinary Compose volume
was left intact. The local reports were saved under `load-test-results/`, which
is Git-ignored. These are results from one local run, not staging evidence or a
production-capacity claim.

### Run the payment test on isolated staging

These scripts create and modify data. Run them only against an isolated,
disposable staging database with synthetic records; never use production, a
shared database, or real student data. The API currently has no authentication,
so keep staging private and restrict network access. The scripts require an
explicit staging confirmation and a host allowlist value matching the API URL.
They do not clean up records; reset the disposable database before repeating
the test.

First set the staging API origin, approved host (including a non-default port if
used), and the branch/program/course IDs. The selected course must have a fee
of at least one taka. The seeder creates 4,980 synthetic students through the
API with no more than four requests active at once; this setup work is outside
the measured 60-second payment window:

```powershell
$env:FEE_LEDGER_LOAD_TEST_ENVIRONMENT = "isolated-staging"
$env:FEE_LEDGER_LOAD_TEST_CONFIRMATION = "I_CONFIRM_ISOLATED_STAGING_ONLY"
$env:FEE_LEDGER_STAGING_API_URL = "https://fee-ledger-staging.example.invalid"
$env:FEE_LEDGER_STAGING_API_APPROVED_HOST = "fee-ledger-staging.example.invalid"
$env:FEE_LEDGER_STAGING_BRANCH_ID = "00000000-0000-0000-0000-000000000001"
$env:FEE_LEDGER_STAGING_PROGRAM_ID = "00000000-0000-0000-0000-000000000002"
$env:FEE_LEDGER_STAGING_COURSE_ID = "00000000-0000-0000-0000-000000000003"
$env:FEE_LEDGER_LOAD_TEST_FIXTURES_FILE = ".\load-test-results\payment-fixtures.json"
node .\scripts\seed-payment-load-fixtures.mjs
```

In a second PowerShell terminal, configure a read-only PostgreSQL monitoring
role and start the 75-second sampler. It records backend counts, active and
lock-waiting sessions, commits, rollbacks, deadlocks, inserted tuples, and
database block reads/hits every five seconds. It does not collect query text;
use the database provider's monitoring dashboard for CPU, memory, and I/O.
`psql` must be installed, and the monitoring role needs visibility into
`pg_stat_activity` and `pg_stat_database`.

```powershell
$env:FEE_LEDGER_LOAD_TEST_ENVIRONMENT = "isolated-staging"
$env:FEE_LEDGER_LOAD_TEST_CONFIRMATION = "I_CONFIRM_ISOLATED_STAGING_ONLY"
$env:FEE_LEDGER_STAGING_METRICS_HOST = "staging-postgres.example.invalid"
$env:FEE_LEDGER_STAGING_METRICS_PORT = "5432"
$env:FEE_LEDGER_STAGING_METRICS_DATABASE = "student_fee_ledger_staging"
$env:FEE_LEDGER_STAGING_METRICS_USER = "ledger_metrics_readonly"
$env:FEE_LEDGER_STAGING_METRICS_PASSWORD = "SET_THIS_IN_YOUR_LOCAL_SESSION"
$env:FEE_LEDGER_STAGING_METRICS_SSLMODE = "require"
.\scripts\sample-payment-load-db.ps1 -DurationSeconds 75 -SampleIntervalSeconds 5
```

While the sampler is running, run the payment workload from the first terminal:

```powershell
$env:FEE_LEDGER_LOAD_TEST_FIXTURES_FILE = (Resolve-Path $env:FEE_LEDGER_LOAD_TEST_FIXTURES_FILE).Path
$k6Env = @(
  "FEE_LEDGER_LOAD_TEST_ENVIRONMENT=$env:FEE_LEDGER_LOAD_TEST_ENVIRONMENT",
  "FEE_LEDGER_LOAD_TEST_CONFIRMATION=$env:FEE_LEDGER_LOAD_TEST_CONFIRMATION",
  "FEE_LEDGER_STAGING_API_URL=$env:FEE_LEDGER_STAGING_API_URL",
  "FEE_LEDGER_STAGING_API_APPROVED_HOST=$env:FEE_LEDGER_STAGING_API_APPROVED_HOST",
  "FEE_LEDGER_STAGING_BRANCH_ID=$env:FEE_LEDGER_STAGING_BRANCH_ID",
  "FEE_LEDGER_LOAD_TEST_FIXTURES_FILE=$env:FEE_LEDGER_LOAD_TEST_FIXTURES_FILE"
)
$k6Args = @('run')
foreach ($entry in $k6Env) { $k6Args += @('--env', $entry) }
$k6Args += '.\scripts\payment-api-load-test.js'
k6 @k6Args
```

The k6 runner uses a constant-arrival-rate executor. It exits nonzero if any
scheduled iteration is dropped, an HTTP request fails, or a payment response
does not match its student, branch, amount, and receipt fields. The JSON report
contains request/error counts and latency percentiles. The database CSV contains
cumulative PostgreSQL counters; compare successive samples for deltas. The
repository currently has no deployed staging environment, so no sustained
API-load result is claimed until this procedure is run there.

## Project structure

```text
backend/       ASP.NET Core API
backend.tests/ Backend unit and PostgreSQL workflow tests
frontend/      React + TypeScript web app
scripts/       Local and staging load-test tools
DECISIONS.md   Scope, assumptions, and trade-offs
AI_USAGE.md    AI tools used and review notes
README.md      Setup and validation instructions
```
