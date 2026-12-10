# Student Fee & Due Ledger

A web application for managing training-institute branches, programs, course
fees, student enrollment, fee payments, payment reversals, receipts, and daily
collection reports.

The backend includes the PostgreSQL schema and APIs for branch/program/course
setup, enrollment, student balances, payments, reversals, receipts, and daily
collection reports. The React frontend provides the cashier and setup screens
and integrates with those APIs.

## Technology

- Backend: C# / ASP.NET Core Web API on .NET 10
- Frontend: React 19, TypeScript, and Vite
- Database: PostgreSQL, managed with EF Core Code First migrations
- Optional cache: Redis (only if justified; see [DECISIONS.md](DECISIONS.md))

## Prerequisites

- .NET 10 SDK
- Node.js 20.19+ or 22.12+, with npm
- PostgreSQL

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

Create operations return `201 Created` with a `Location` header. Validation and
business errors use Problem Details; expected status codes include `400`,
`404`, `409`, and `422` as documented in [DECISIONS.md](DECISIONS.md). Sample
requests for every endpoint are in [backend.http](backend.http). In Development,
the OpenAPI document is available at <http://localhost:8080/openapi/v1.json>.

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

Run the frontend workflow tests, production build, and lint checks from the
repository root:

```powershell
npm.cmd --prefix .\frontend test
npm.cmd --prefix .\frontend run build
npm.cmd --prefix .\frontend run lint
```

The Vitest and React Testing Library tests exercise enrollment validation and
fee preview, cross-branch student search and ledger opening, payment and
reversal success/error feedback, and collection date selection and retry. They
mock the API boundary, so they do not require a running backend or PostgreSQL.

For local development, Vite proxies API requests to `http://localhost:8080`,
so the backend should be running in another terminal. When hosting the
frontend separately, copy `frontend/.env.example` to `frontend/.env` and set
`VITE_API_BASE_URL` to the backend origin. The selected cashier branch is
remembered in the browser; it is workflow context, not authentication. Night
mode is enabled by default, and the theme toggle remembers the cashier's choice.
Student search is performed by the API across all enrollment branches and
pages. Payments and reversals are attributed to the currently selected cashier
branch. Redis is intentionally deferred and is not required.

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
within 60 seconds. Its measured duration and rate are written to the test
output; this is a PostgreSQL-backed regression check, not a production-capacity
guarantee. HTTP integration tests boot the real
ASP.NET pipeline in process and verify create/read/payment/reversal/report
responses, Problem Details, and `Location` headers. Unit tests cover discount
boundaries and HTTP error mapping.

To run only tests that do not require PostgreSQL:

```powershell
dotnet test .\backend.tests\backend.tests.csproj --filter "FullyQualifiedName!~LedgerWorkflowTests"
```

To run the payment throughput check by itself and display its measured rate:

```powershell
dotnet test .\backend.tests\backend.tests.csproj --configuration Release --filter "FullyQualifiedName~ProcessesTwoHundredPaymentsWithinOneMinute" --logger "console;verbosity=detailed"
```

### GitHub Actions CI

The `CI` workflow in `.github/workflows/ci.yml` runs on every push and pull
request. Its backend job starts a temporary PostgreSQL 16 service, waits for its
health check, and runs the complete test suite against the dedicated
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

## Project structure

```text
backend/       ASP.NET Core API
backend.tests/ Backend unit and PostgreSQL workflow tests
frontend/      React + TypeScript web app
DECISIONS.md   Scope, assumptions, and trade-offs
AI_USAGE.md    AI tools used and review notes
README.md      Setup and validation instructions
```
