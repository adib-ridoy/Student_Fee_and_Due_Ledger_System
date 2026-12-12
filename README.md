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
- k6 (only needed for the staging payment API load test)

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

### Optional local API load test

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

### Staging payment API load test

The staging-only write test sends 83 `POST /students/{studentId}/payments`
requests per second for 60 seconds (4,980 requests total), using a distinct
synthetic student per request and one branch. It preallocates 32 virtual users
and can scale to 64; it reports started requests, achieved rate, dropped
iterations, HTTP failure and payment-response success rates, status counts, and
average/p50/p90/p95/p99/max latency. It writes a JSON report under the ignored
`load-test-results/` directory. This is a payment-write scenario, not a mixed
read/write workload.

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
