# Scope and Decisions

## 1. Product scope

This application manages fee collection for a training institute with multiple
branches. A branch has programs, a program has courses with fees, and a student
enrolls in one program at one branch and selects one or more of that program's
courses. The system records the student's discount, payable amount, payments,
receipts, payment reversals, and branch collection reports.

The UI has no login. A cashier selects the branch from a page-level dropdown;
that branch is the counter receiving payments and processing reversals. The
cashier can search students enrolled at any branch. The required screens are
setup, enrollment, student list, student details/payment history, and daily
collection.

Authentication, authorization, multiple currencies, refunds that involve an
external payment provider, and multi-institute tenancy are outside this
assignment's stated scope.

## 2. Decisions where the brief is explicit

- Backend: C# on .NET 8 or newer; frontend: React 18 or newer; database:
  PostgreSQL.
- Use EF Core Code First migrations with the Npgsql PostgreSQL provider.
- Backend listens on `http://localhost:8080`. The PostgreSQL connection is
  configured through `ConnectionStrings__DefaultConnection`; the frontend's
  backend URL will use an environment variable when API integration is added.
- `discountPercent` is between 0 and 100 inclusive.
- Calculate discount from the combined fee of the selected courses:
  `round(totalFee * discountPercent / 100)` to a whole taka using
  `MidpointRounding.AwayFromZero`. Percentages may have up to two decimal
  places. Payable is `totalFee - discount`.
- Changing a course's current fee does not change existing students'
  enrollment-time fees, discounts, payable amounts, or dues.
- Due is payable minus non-reversed payments. A payment that exceeds the
  current due is rejected with HTTP 422.
- A payment can be reversed at most once. A repeated reversal is rejected with
  HTTP 409. Reversals are retained in the audit history; payments are not
  deleted.
- Receipt numbers are 10 digits and globally unique, with a branch-specific
  prefix and sequence.
- Use `Asia/Dhaka` (UTC+6) for the UI's dates and times. The server stores
  timestamps in UTC; a report date is interpreted as a Bangladesh calendar day.
- Concurrent payment and reversal work for the same student must not permit
  overpayment or an incorrect due.
- All cashier/admin work is done in the UI; users should not need Postman or
  direct database access.

## 3. Additional implementation decisions

- The initial scaffold uses .NET 10, React 19, and TypeScript, all within the
  specification's minimum versions.
- Use Redis as an optional cache for branch and program lists; PostgreSQL
  remains the source of truth. This is a focused candidate for reducing
  repeated catalog queries, not a claim of measured performance improvement.
- Provide fictional demo records only through an explicitly requested Docker
  Compose `demo` profile. This lets reviewers explore the workflows immediately
  without silently mixing sample records into a fresh database intended for
  real use.
- Treat demo data as a disposable evaluation stage: it makes it easier to test
  and understand the workflows before entering practical records. When the user
  is ready to start clean, they can explicitly delete the Compose database
  volume and start without the demo profile. Make this reset a deliberate user
  action because it permanently deletes all data in that volume, not just the
  seeded records; never clear it automatically.
- Apply EF Core migrations before demo seeding, and run the seeder as a
  one-shot service that must succeed before the API starts in demo mode. Keep
  the seed transactional and repeat-safe so a restart cannot duplicate or
  overwrite sample records, student balances, payments, or receipt numbers.
- Keep demo seed records in application code rather than a full database dump.
  The schema remains owned by EF migrations, and the sample records can evolve
  with that schema without restoring stale PostgreSQL metadata.
- Demo mobile values are reserved placeholders, and all sample names and
  payment events are fabricated. Never export local student data into the
  repository as demo content.

### Redis use cases and decision

- Common Redis use cases include caching, shared session storage, rate
  limiting, queues and background jobs, publish/subscribe messaging and
  streams, counters, leaderboards, geospatial lookups, and distributed
  coordination or locks. These are examples rather than an exhaustive list;
  each has different reliability and operational requirements.
- Choose branch and program lists as a small, understandable cache-aside use
  case: the UI repeatedly reads them, and they generally change less often than
  financial records. Programs include current course fees, so program creation
  and course fee changes must invalidate that list; branch creation invalidates
  the branch list.
- Keep entries for at most 30 seconds and invalidate after successful catalog
  writes. A Redis version check prevents a read begun before an invalidation
  from writing its older result back afterward. PostgreSQL and Redis do not
  share a transaction, so invalidation failures, a crash between database
  commit and invalidation, and changes made outside the API may temporarily
  leave lists stale. The short expiry bounds this risk without claiming strict
  consistency.
- On Redis connection or operation failures, log the problem and query
  PostgreSQL instead; cache failure must not make catalog operations depend on
  Redis. Do not cache student balances, payments, receipts, or reports, and
  never use Redis as the authority for validating financial transactions.
- Compose enables a local, non-persistent Redis cache. Host execution remains
  usable without Redis. Separate database environments need separate Redis
  instances or key prefixes so they cannot return each other's cached data.
  The local Compose configuration is not production-ready.

### Enrollment and money

- A student belongs to exactly one branch and one program. Each enrollment
  selects at least one course from that program, with no duplicate course
  selection.
- Copy each selected course's fee into the student's enrollment record. Keep
  the program's current course fee separately for future enrollments.
- Store fee, discount, payable, payment, and reversal amounts as whole BDT
  taka. Reject zero or negative payment amounts.
- Permit partial payments. Require the total of non-reversed payments not to
  exceed the enrollment's payable amount.
- Do not allow deleting a course or enrollment once it is referenced by a
  student or financial record. Use fee updates and payment reversals instead.

### Payments, receipts, and concurrency

- A receipt number is 10 digits: a unique two-digit branch code (`01`-`99`)
  followed by that branch's eight-digit sequence, starting at `00000001`.
  Assign each branch a unique code when it is created; codes are not reused.
  Allocate the next sequence transactionally and never reuse a receipt number,
  including after a reversal. This limits the system to 99 branches.
- Branch creation serializes code allocation and advances from the greatest
  existing code. There is no branch-deletion endpoint, so an assigned prefix
  cannot be freed and reused through the application.
- A reversal cancels the full payment; partial reversals are not supported.
  Record the reversal time and reason, and require a non-blank reason in the UI.
- Process payment creation and reversal in a database transaction that locks
  or otherwise serializes updates for that student. Recalculate due within
  that transaction before accepting a payment.
- Students remain attached to their enrollment branch, but may pay at any
  branch counter. Store the collecting branch on the payment, use that branch's
  receipt sequence, and include the receipt in that branch's report.
- Attribute a reversal to the branch selected by the cashier when processing
  it. Store that branch independently of both the student's enrollment branch
  and the original collecting branch; include the reversal in the processing
  branch's report.
- Existing reversed payments have no recorded processing branch. The migration
  assigns their original collecting branch as the best available historical
  attribution so they remain visible in reports.

### Daily collection reports

- Assign each receipt to the collecting branch and report day using its
  `ReceivedAtUtc` instant converted to the `Asia/Dhaka` calendar date. Include
  it in gross received even if it is reversed later; a reversal must not erase
  the original receipt.
- Assign each reversal to the report day containing its `ReversedAtUtc` instant.
  Attribute it to the branch that processed it, show it separately from
  receipts, and calculate daily net collection as `gross received at this
  branch on that day - reversals processed at this branch on that day`.
- A same-day reversal appears in the receipt branch's report and in the
  processing branch's reversal details. It nets to zero only when both events
  belong to the same branch and report day. A reversal processed at a different
  branch appears there as a negative collection and does not rewrite the
  original receipt branch's report.
  Reversed payments do not count toward the student's current paid total or
  reduce their current due.
- Convert each Dhaka calendar day's midnight boundaries to UTC and query using
  the half-open interval `[start, next day start)`. This makes an event exactly
  at midnight belong to one day only and avoids dependence on the server's or
  cashier's local timezone.
- The collection endpoint accepts only the exact `YYYY-MM-DD` date format and
  returns the time zone used to interpret the requested calendar day.

### Branch due reports

- Group students by their enrollment branch and program; the branch that
  collected a payment does not change which branch's due report includes it.
- Calculate each student's due from the enrollment-time payable amount minus
  payments that have not been reversed. Reversed payments do not reduce due.
- Include programs with enrolled students even when their current total due is
  zero. An existing branch with no students returns zero due and an empty
  program list.

### Validation and API behavior

- Validate required names, valid branch/program/course relationships,
  percentage range, positive whole-taka amounts, and report date format at the
  API boundary.
- Use HTTP 404 for missing records, HTTP 400 for malformed or invalid input,
  HTTP 409 for conflicting operations (including a repeated reversal), and
  HTTP 422 for a validly formed payment that exceeds the due.
- Return clear, user-safe error messages. Do not expose stack traces or
  database details to the UI.
- Create endpoints return `201 Created` and a `Location` header; catalog name
  conflicts return `409 Conflict`. Student listing is ordered by name and
  paged with a default page size of 50 and a maximum page size of 100.
- Expected validation and business failures use RFC 7807 Problem Details so
  clients receive the same structured error shape across endpoints.
- The PostgreSQL workflow suite checks throughput with 200 one-taka payments
  for distinct students and a maximum of eight active payment operations,
  requiring all payments to persist with unique receipts within 60 seconds.
  This service-level test runs only against the dedicated test database and is
  a regression check, not a production-capacity guarantee.

### API contract choices beyond the endpoint list

- `POST /students` returns `201 Created` with a `Location` pointing to the
  required `GET /students/{studentId}` enrollment ledger.
- The branch, program, and payment create responses point to
  `GET /branches/{branchId}`, `GET /programs/{programId}`, and
  `GET /payments/{paymentId}` respectively. These read-only detail endpoints
  are additional to the listed routes; they make each `201 Created` response's
  `Location` header resolve to the resource that was created.
- `GET /students` accepts `page` and `pageSize` and returns
  `{ items, page, pageSize, totalCount }` rather than an unbounded array. The
  default page size is 50 and the maximum is 100 to bound query and response
  costs while still allowing clients to navigate the complete register.
- Student search accepts an optional enrollment branch ID and search text for
  name or mobile. Without a branch filter it searches the whole register.
  Filtering happens before paging so results are correct across the complete
  matching set, rather than only within the currently displayed page.
- A daily collection response includes gross received amount, reversed amount,
  net collection, counts, and payment/reversal detail arrays. The totals make
  the daily calculation explicit, while the details preserve traceability for
  cashier review; a reversal is listed on its processing date, not silently
  deducted from an earlier day's report.
- API date-time fields use `DateTimeOffset` with a UTC offset. This makes the
  stored UTC instant explicit to clients and avoids interpreting an
  unspecified local time.
- `POST /students/{studentId}/payments` returns `201 Created` with a
  `Location` for the payment lookup route. Reversal returns `200 OK` with the
  updated payment because it changes an existing payment rather than creating
  a separate payment resource. `PATCH /courses/{courseId}` returns `200 OK`
  with the updated course so clients can immediately display its new fee.

## 4. Trade-offs and production notes

### Authentication, authorization, and cashier audit

- Authentication, authorization, and cashier identity in the audit trail are
  explicitly deferred. They are not required for the current assignment scope
  and will be addressed in later work; do not implement them as part of the
  current deliverable.
- This deferral means the current API does not establish who is viewing
  student
  data, taking a payment, or reversing one. That is acceptable for the current
  assignment, but the application must not be presented as ready for real
  deployment with personal or financial data.
- Before a production deployment, authenticate staff through a managed
  identity provider or another established authentication system. Authorize
  every API operation on the server; hiding controls in the UI is not access
  control. Define roles such as administrator and cashier, and enforce
  branch-level permissions for student records, collection reports, payments,
  and reversals.
- As part of that future work, record the authenticated staff identifier with
  each payment, reversal, and sensitive administrative change. Keep the event
  time, branch, action, affected record, and reversal reason in an audit
  history that ordinary application users cannot edit or delete. A branch ID
  supplied by the UI is not proof that the authenticated cashier is permitted
  to act for that branch.
- At that time, protect credentials and sessions according to the chosen
  authentication mechanism, require HTTPS, and review privacy, retention, and
  access policies for student data.

### Deployment and database operations

- Passing local builds and integration tests does not establish that the
  application is safely deployable or recoverable in production. Choose and
  document the hosting topology, supported configuration, and operational
  owner before deployment.
- Keep secrets out of source control and logs; inject them through a secrets
  manager or protected deployment configuration and define a rotation process.
  Use encrypted connections and least-privilege database credentials. Do not
  use the test database, development credentials, or trust authentication for
  production.
- Establish automated database backups and regularly test restoring them.
  Plan schema migrations for deployment, including backup and recovery steps
  for changes to financial data. Define availability and recovery objectives
  rather than assuming that a successful migration or health check provides
  disaster recovery.
- Add operational monitoring for application health, request failures and
  latency, database availability and connection usage, and payment/reversal
  errors. Use structured logs and correlation IDs for investigation, but do
  not log passwords, tokens, or unnecessary student/payment details. Configure
  alerts and document incident-response steps.

### Capacity and load-test evidence

- The PostgreSQL workflow load test submits 200 one-taka payments for distinct
  students, with at most eight payment operations active at once. It checks
  that all payments persist with unique receipts within 60 seconds. It calls
  the payment service directly, not the HTTP API. The test output labels its
  short batch's per-minute rate as an extrapolation, not a sustained one-minute
  measurement.
- The test is useful as a bounded database-backed regression check, but it does
  not prove production capacity, HTTP/API throughput, or performance under
  mixed traffic. In particular, the desired target of 5,000 API requests per
  minute (about 83 requests per second) remains unverified.
- Staging-only tooling is provided to seed synthetic payment fixtures, send a
  k6 constant-arrival-rate workload of 83 payment requests per second through
  the HTTP API for 60 seconds, and sample read-only PostgreSQL statistics. No
  result is claimed: the project does not currently have a deployed staging
  environment, and these tools must only be run against an isolated disposable
  database.
- Before making a capacity claim, load-test the deployed API in a production-
  like, isolated environment. Define the request mix and branch distribution,
  ramp up to the target, and sustain it long enough to observe latency,
  failures, database connection usage, CPU, and lock waits. Check percentile
  latency and error rates as well as requests completed; do not run high-load
  tests against production or a shared database.
- Payment creation locks the student's ledger and the collecting branch's
  receipt counter inside a transaction. The branch counter is a serialization
  point for payments at that branch. Measure this contention under the target
  workload before optimizing it, and preserve atomic due checks, receipt
  uniqueness, and non-reuse when changing the allocation strategy.

### Financial and scaling trade-offs

- Branch-coded sequential receipt numbers are easy to identify and audit.
  Their allocation must remain transactional so simultaneous cashiers cannot
  receive duplicate or reused numbers. The two-digit code imposes a 99-branch
  limit, as required.
- Keeping enrollment-time fee snapshots preserves historical charges while
  allowing administrators to update current course fees for future students.
- Counting reversals on the reversal date preserves the history of what was
  collected and later corrected on each day, rather than silently changing an
  earlier report.
- Redis is optional for the catalog. Measure before expanding its use.
  PostgreSQL transactions remain the source of truth for money, receipt
  allocation, and ledger consistency; a cache must never become authoritative
  for those values.

## 5. Code quality conventions

- Apply SOLID principles where they improve separation of responsibilities,
  testability, and maintainability; avoid adding abstractions without a clear
  benefit.
- Keep code focused, readable, and consistent with the framework's established
  patterns.
- Add concise comments at the start of meaningful code blocks to explain their
  purpose when it is not self-evident. Avoid comments that merely repeat what
  obvious statements already say.
