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
- Redis is deferred until the end of the project and will only be added if a
  concrete caching need is identified. PostgreSQL remains the source of truth.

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

- The no-login requirement keeps the assignment flow simple, but it is not
  appropriate for a real deployment with multiple cashiers or sensitive
  student data. Add authentication, authorization, and cashier audit identity
  before production use.
- Branch-coded sequential receipt numbers are easy to identify and audit.
  Their allocation must be transactional so simultaneous cashiers cannot receive duplicate numbers. The two-digit code imposes a 99-branch limit, as required.
- Keeping enrollment-time fee snapshots preserves historical charges while
  allowing administrators to update current course fees for future students.
- Counting reversals on the reversal date preserves the history of what was
  collected and later corrected on each day, rather than silently changing an
  earlier report.
- Redis is optional. Do not add it unless the implementation has a concrete
  cache or coordination need; PostgreSQL transactions remain the source of
  truth for money and receipt allocation.

## 5. Code quality conventions

- Apply SOLID principles where they improve separation of responsibilities,
  testability, and maintainability; avoid adding abstractions without a clear
  benefit.
- Keep code focused, readable, and consistent with the framework's established
  patterns.
- Add concise comments at the start of meaningful code blocks to explain their
  purpose when it is not self-evident. Avoid comments that merely repeat what
  obvious statements already say.
