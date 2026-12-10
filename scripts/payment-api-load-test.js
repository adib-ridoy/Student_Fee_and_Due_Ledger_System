import exec from 'k6/execution'
import http from 'k6/http'
import { check } from 'k6'
import { Counter, Rate } from 'k6/metrics'

// Constant-arrival payment-write test; only run against confirmed staging or a disposable loopback database.
const requestsPerSecond = 83
const durationSeconds = 60
const duration = `${durationSeconds}s`
const requestCount = requestsPerSecond * durationSeconds
const preAllocatedVirtualUsers = 32
const maximumVirtualUsers = 64
const confirmation = 'I_CONFIRM_ISOLATED_STAGING_ONLY'
const statusCodes = [201, 400, 401, 403, 404, 409, 422, 429, 500, 502, 503, 504]

// Require an explicit confirmation so this write workload cannot be started accidentally.
if (__ENV.FEE_LEDGER_LOAD_TEST_ENVIRONMENT !== 'isolated-staging' ||
    __ENV.FEE_LEDGER_LOAD_TEST_CONFIRMATION !== confirmation) {
  throw new Error('Explicit isolated-staging confirmation is required.')
}

// Restrict the target to an approved origin; remote hosts must use HTTPS.
const baseUrl = __ENV.FEE_LEDGER_STAGING_API_URL || ''
const approvedHost = (__ENV.FEE_LEDGER_STAGING_API_APPROVED_HOST || '').toLowerCase()
const originMatch = /^(https?):\/\/([^/?#]+)\/?$/i.exec(baseUrl)
if (!originMatch || originMatch[2].toLowerCase() !== approvedHost ||
    originMatch[2].includes('@')) {
  throw new Error('Set an origin-only API URL whose host matches the approved staging host.')
}

const protocol = originMatch[1].toLowerCase()
const authority = originMatch[2].toLowerCase()
const isLoopback = /^(localhost|127\.0\.0\.1|\[::1\])(?::\d+)?$/.test(authority)
if (protocol !== 'https' && !isLoopback) {
  throw new Error('Remote staging targets must use HTTPS.')
}

const environmentLabel = isLoopback ? 'local disposable' : 'isolated staging'
const apiOrigin = `${protocol}://${authority}`
const branchId = __ENV.FEE_LEDGER_STAGING_BRANCH_ID || ''
const fixturePath = __ENV.FEE_LEDGER_LOAD_TEST_FIXTURES_FILE || ''
const reportPath = __ENV.FEE_LEDGER_LOAD_TEST_REPORT_FILE ||
  'load-test-results/payment-api-load-summary.json'
const guidPattern = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i
if (!guidPattern.test(branchId) || !fixturePath) {
  throw new Error('A staging branch GUID and payment fixture file are required.')
}

// Verify the fixture belongs to this branch and has one distinct student per scheduled payment.
const fixture = JSON.parse(open(fixturePath))
if (typeof fixture.branchId !== 'string' ||
    fixture.branchId.toLowerCase() !== branchId.toLowerCase() ||
    !Array.isArray(fixture.studentIds) ||
    fixture.studentIds.length < requestCount) {
  throw new Error(`The fixture must contain at least ${requestCount} students for this branch.`)
}

const studentIds = fixture.studentIds.slice(0, requestCount)
if (studentIds.some(studentId => typeof studentId !== 'string' || !guidPattern.test(studentId)) ||
    new Set(studentIds.map(studentId => studentId.toLowerCase())).size !== requestCount) {
  throw new Error(`The fixture must contain ${requestCount} distinct student GUIDs.`)
}

const paymentSuccess = new Rate('payment_success')
const paymentStatusCounters = Object.fromEntries(
  statusCodes.map(status => [status, new Counter(`payment_http_status_${status}`)]),
)
const paymentOtherStatusCounter = new Counter('payment_http_status_other')

export const options = {
  scenarios: {
    payment_writes: {
      executor: 'constant-arrival-rate',
      rate: requestsPerSecond,
      timeUnit: '1s',
      duration,
      preAllocatedVUs: preAllocatedVirtualUsers,
      maxVUs: maximumVirtualUsers,
      gracefulStop: '10s',
    },
  },
  summaryTrendStats: ['avg', 'min', 'med', 'max', 'p(90)', 'p(95)', 'p(99)'],
  // Fail the run if requests error, payment data is invalid, or the generator misses scheduled arrivals.
  thresholds: {
    http_req_failed: ['rate==0'],
    payment_success: ['rate==1'],
    dropped_iterations: ['count==0'],
  },
}

export default function () {
  // Map each arrival to a unique student to avoid concurrent payments on the same ledger.
  const iteration = exec.scenario.iterationInTest
  const studentId = studentIds[iteration]
  if (!studentId) {
    paymentSuccess.add(false)
    return
  }

  const response = http.post(
    `${apiOrigin}/students/${studentId}/payments`,
    JSON.stringify({ branchId, amount: 1 }),
    {
      headers: {
        Accept: 'application/json, application/problem+json',
        'Content-Type': 'application/json',
      },
      tags: { name: 'POST /students/{studentId}/payments' },
      timeout: '10s',
    },
  )

  const statusCounter = paymentStatusCounters[response.status] || paymentOtherStatusCounter
  statusCounter.add(1)

  let payment
  try {
    payment = response.json()
  } catch {
    payment = null
  }

  const responseMatchesRequest =
    response.status === 201 &&
    payment &&
    typeof payment.receiptNumber === 'string' &&
    payment.receiptNumber.length > 0 &&
    typeof payment.studentId === 'string' &&
    payment.studentId.toLowerCase() === studentId.toLowerCase() &&
    typeof payment.branchId === 'string' &&
    payment.branchId.toLowerCase() === branchId.toLowerCase() &&
    payment.amount === 1
  const passed = check(response, {
    'payment returns HTTP 201 and matching ledger/receipt data': () => responseMatchesRequest,
  })
  paymentSuccess.add(passed)
}

function metricValue(data, metricName, valueName) {
  return data.metrics[metricName]?.values?.[valueName] ?? 0
}

export function handleSummary(data) {
  // Save a compact JSON report while printing the key measurements to the terminal.
  const statusCounts = {}
  for (const status of statusCodes) {
    const count = metricValue(data, `payment_http_status_${status}`, 'count')
    if (count > 0) statusCounts[status] = count
  }
  const otherStatusCount = metricValue(data, 'payment_http_status_other', 'count')
  if (otherStatusCount > 0) {
    statusCounts.other = otherStatusCount
  }

  const report = {
    target: apiOrigin,
    endpoint: 'POST /students/{studentId}/payments',
    environment: environmentLabel,
    testType: `${environmentLabel} HTTP API payment-write load test`,
    fixtureRunId: fixture.runId,
    targetRequestsPerSecond: requestsPerSecond,
    durationSeconds,
    scheduledRequests: requestCount,
    startedRequests: metricValue(data, 'http_reqs', 'count'),
    achievedRequestsPerSecond: Number(metricValue(data, 'http_reqs', 'rate').toFixed(2)),
    droppedArrivals: metricValue(data, 'dropped_iterations', 'count'),
    failedHttpRate: metricValue(data, 'http_req_failed', 'rate'),
    successfulPaymentRate: metricValue(data, 'payment_success', 'rate'),
    statusCounts,
    latencyMilliseconds: {
      average: metricValue(data, 'http_req_duration', 'avg'),
      p50: metricValue(data, 'http_req_duration', 'med'),
      p90: metricValue(data, 'http_req_duration', 'p(90)'),
      p95: metricValue(data, 'http_req_duration', 'p(95)'),
      p99: metricValue(data, 'http_req_duration', 'p(99)'),
      max: metricValue(data, 'http_req_duration', 'max'),
    },
    capturedAtUtc: new Date().toISOString(),
    note: `One 60-second run against ${environmentLabel}; not a production-capacity guarantee.`,
  }

  const output = [
    `Payment API load-test result (${environmentLabel})`,
    `Target: ${report.targetRequestsPerSecond} requests/s for ${report.durationSeconds}s`,
    `Started: ${report.startedRequests}/${report.scheduledRequests}; achieved: ` +
      `${report.achievedRequestsPerSecond} requests/s; dropped: ${report.droppedArrivals}`,
    `HTTP failures: ${(report.failedHttpRate * 100).toFixed(2)}%; ` +
      `payment response success: ${(report.successfulPaymentRate * 100).toFixed(2)}%`,
    `Latency: avg ${report.latencyMilliseconds.average.toFixed(1)} ms, ` +
      `p50 ${report.latencyMilliseconds.p50.toFixed(1)} ms, ` +
      `p95 ${report.latencyMilliseconds.p95.toFixed(1)} ms, ` +
      `p99 ${report.latencyMilliseconds.p99.toFixed(1)} ms, ` +
      `max ${report.latencyMilliseconds.max.toFixed(1)} ms`,
    `HTTP statuses: ${JSON.stringify(statusCounts)}`,
    `JSON report: ${reportPath}`,
  ].join('\n') + '\n'

  return {
    stdout: output,
    [reportPath]: `${JSON.stringify(report, null, 2)}\n`,
  }
}
