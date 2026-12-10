import { mkdir, writeFile } from 'node:fs/promises'
import path from 'node:path'
import { performance } from 'node:perf_hooks'
import {
  getStagingApiOrigin,
  requireEnvironmentVariable,
  stagingConfirmation,
  validateGuid,
  verifyStagingApi,
} from './staging-load-test-utils.mjs'

// Create one unique synthetic enrolment for every payment iteration in the 60-second k6 run.
const fixtureStudentCount = 4980
// Keep setup traffic modest so seeding does not become a separate load test.
const maximumConcurrency = 4
const requestTimeoutMilliseconds = 10000

function printUsage() {
  console.log(`Usage:
  node .\\scripts\\seed-payment-load-fixtures.mjs

Creates ${fixtureStudentCount} synthetic student enrollments through the staging API.
The staging database is not cleaned up by this script; reset the disposable database
before retrying or after completing the load test.

Required environment variables:
  FEE_LEDGER_LOAD_TEST_ENVIRONMENT=isolated-staging
  FEE_LEDGER_LOAD_TEST_CONFIRMATION=${stagingConfirmation}
  FEE_LEDGER_STAGING_API_URL
  FEE_LEDGER_STAGING_API_APPROVED_HOST
  FEE_LEDGER_STAGING_BRANCH_ID
  FEE_LEDGER_STAGING_PROGRAM_ID
  FEE_LEDGER_STAGING_COURSE_ID
  FEE_LEDGER_LOAD_TEST_FIXTURES_FILE`)
}

async function seedStudent(apiOrigin, branchId, programId, courseId, index, runId) {
  // Give each enrolment a run-scoped identity so fixture batches do not reuse student data.
  const response = await fetch(new URL('/students', apiOrigin), {
    method: 'POST',
    headers: {
      Accept: 'application/json, application/problem+json',
      'Content-Type': 'application/json',
    },
    body: JSON.stringify({
      branchId,
      programId,
      name: `LOADTEST-${runId}-${String(index + 1).padStart(4, '0')}`,
      mobile: `019${runId}${String(index + 1).padStart(4, '0')}`,
      discountPercent: 0,
      courseIds: [courseId],
    }),
    redirect: 'manual',
    signal: AbortSignal.timeout(requestTimeoutMilliseconds),
  })

  if (response.status !== 201) {
    throw new Error(`Enrollment ${index + 1} returned HTTP ${response.status}.`)
  }

  const student = await response.json()
  if (typeof student.id !== 'string' || student.dueAmount < 1) {
    throw new Error(`Enrollment ${index + 1} did not return a student with positive due.`)
  }
  return validateGuid(student.id, `Enrollment ${index + 1} student ID`)
}

async function main() {
  if (process.argv.includes('--help')) {
    printUsage()
    return
  }
  if (process.argv.length > 2) {
    throw new Error('Unknown arguments. Use --help for required environment variables.')
  }

  // Validate the target and catalog IDs before creating any synthetic records.
  const apiOrigin = getStagingApiOrigin()
  const branchId = validateGuid(
    requireEnvironmentVariable('FEE_LEDGER_STAGING_BRANCH_ID'),
    'FEE_LEDGER_STAGING_BRANCH_ID',
  )
  const programId = validateGuid(
    requireEnvironmentVariable('FEE_LEDGER_STAGING_PROGRAM_ID'),
    'FEE_LEDGER_STAGING_PROGRAM_ID',
  )
  const courseId = validateGuid(
    requireEnvironmentVariable('FEE_LEDGER_STAGING_COURSE_ID'),
    'FEE_LEDGER_STAGING_COURSE_ID',
  )
  const fixturePath = path.resolve(
    requireEnvironmentVariable('FEE_LEDGER_LOAD_TEST_FIXTURES_FILE'),
  )

  await verifyStagingApi(apiOrigin)

  const runId = Date.now().toString()
  const studentIds = []
  let nextIndex = 0
  let failure

  async function worker() {
    while (!failure) {
      // Claim the index before awaiting so each worker creates a different student.
      const index = nextIndex
      nextIndex += 1
      if (index >= fixtureStudentCount) return

      try {
        studentIds[index] = await seedStudent(
          apiOrigin,
          branchId,
          programId,
          courseId,
          index,
          runId,
        )
      } catch (error) {
        // Stop assigning work after an error; already-running requests may still complete.
        failure = error instanceof Error ? error.message : String(error)
      }
    }
  }

  const startedAt = performance.now()
  await Promise.all(Array.from({ length: maximumConcurrency }, () => worker()))
  const elapsedSeconds = (performance.now() - startedAt) / 1000

  if (failure) {
    throw new Error(
      `Fixture seeding stopped after ${studentIds.filter(Boolean).length} enrollments: ${failure}. ` +
      'Partial synthetic records remain in staging; reset the disposable database before retrying.',
    )
  }

  // Preserve ID order because the payment runner selects a student by iteration number.
  await mkdir(path.dirname(fixturePath), { recursive: true })
  await writeFile(
    fixturePath,
    `${JSON.stringify({ runId, branchId, studentIds }, null, 2)}\n`,
    'utf8',
  )
  console.log(`Seeded ${studentIds.length} synthetic students in ${elapsedSeconds.toFixed(1)} seconds.`)
  console.log(`Fixture file: ${fixturePath}`)
}

try {
  await main()
} catch (error) {
  console.error(`Fixture seeding failed: ${error instanceof Error ? error.message : String(error)}`)
  process.exitCode = 1
}
