// Bounded, read-only local API smoke test; payment writes use the separate k6 runner.
import { performance } from 'node:perf_hooks'

// Hard caps intentionally constrain the workload; the smaller defaults make a first run gentle.
const limits = {
  durationSeconds: 60,
  concurrency: 25,
  requestsPerSecond: 20,
  timeoutMilliseconds: 5000,
}

const defaults = {
  baseUrl: 'http://localhost:8080',
  durationSeconds: 15,
  concurrency: 5,
  requestsPerSecond: 10,
  branchId: '',
  date: '',
}

function printUsage() {
  // Keep the help text and supported flags self-contained without an argument-parser dependency.
  console.log(`Usage:
  node .\\scripts\\load-test.mjs [options]

Options:
  --base-url <url>                  Local API origin (default: ${defaults.baseUrl})
  --duration-seconds <number>       Run window, 1-${limits.durationSeconds} (default: ${defaults.durationSeconds})
  --concurrency <number>            Concurrent workers, 1-${limits.concurrency} (default: ${defaults.concurrency})
  --requests-per-second <number>    Global request cap, 1-${limits.requestsPerSecond} (default: ${defaults.requestsPerSecond})
  --branch-id <guid>                Also exercise that branch's student/report reads
  --date <YYYY-MM-DD>               Required with --branch-id for collection report reads
  --help                            Show this help

Only read-only GET requests to localhost or loopback addresses are allowed.`)
}

function parseArguments(argumentsList) {
  // Parse only known flags, then validate combinations before any network request starts.
  const options = { ...defaults }
  const optionsWithValues = new Set([
    '--base-url',
    '--duration-seconds',
    '--concurrency',
    '--requests-per-second',
    '--branch-id',
    '--date',
  ])

  for (let index = 0; index < argumentsList.length; index += 1) {
    const option = argumentsList[index]
    if (option === '--help') return { ...options, help: true }
    if (!optionsWithValues.has(option)) {
      throw new Error(`Unknown option: ${option}`)
    }

    const value = argumentsList[index + 1]
    if (!value || value.startsWith('--')) {
      throw new Error(`Missing value for ${option}`)
    }
    index += 1

    switch (option) {
      case '--base-url':
        options.baseUrl = value
        break
      case '--duration-seconds':
        options.durationSeconds = parsePositiveInteger(option, value)
        break
      case '--concurrency':
        options.concurrency = parsePositiveInteger(option, value)
        break
      case '--requests-per-second':
        options.requestsPerSecond = parsePositiveInteger(option, value)
        break
      case '--branch-id':
        options.branchId = value
        break
      case '--date':
        options.date = value
        break
    }
  }

  validateOptions(options)
  return options
}

function parsePositiveInteger(option, value) {
  // Reject decimals, signs, and unsafe values instead of silently coercing user input.
  if (!/^[0-9]+$/.test(value)) {
    throw new Error(`${option} must be a positive whole number.`)
  }
  const parsedValue = Number(value)
  if (!Number.isSafeInteger(parsedValue) || parsedValue < 1) {
    throw new Error(`${option} must be a positive whole number.`)
  }
  return parsedValue
}

function validateOptions(options) {
  // Enforce workload ceilings and require both values for the optional dated report request.
  const branchIdPattern = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i
  if (options.durationSeconds > limits.durationSeconds) {
    throw new Error(`--duration-seconds cannot exceed ${limits.durationSeconds}.`)
  }
  if (options.concurrency > limits.concurrency) {
    throw new Error(`--concurrency cannot exceed ${limits.concurrency}.`)
  }
  if (options.requestsPerSecond > limits.requestsPerSecond) {
    throw new Error(`--requests-per-second cannot exceed ${limits.requestsPerSecond}.`)
  }
  if (Boolean(options.branchId) !== Boolean(options.date)) {
    throw new Error('--branch-id and --date must be supplied together.')
  }
  if (options.branchId && !branchIdPattern.test(options.branchId)) {
    throw new Error('--branch-id must be a GUID.')
  }
  if (options.date && !isValidDate(options.date)) {
    throw new Error('--date must be a valid date in YYYY-MM-DD format.')
  }
}

function isValidDate(value) {
  // The format check validates the shape; the ISO round-trip rejects impossible calendar dates.
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) return false
  const date = new Date(`${value}T00:00:00.000Z`)
  return !Number.isNaN(date.valueOf()) && date.toISOString().slice(0, 10) === value
}

function getLocalApiOrigin(value) {
  let url
  try {
    url = new URL(value)
  } catch {
    throw new Error('--base-url must be a valid local HTTP(S) origin.')
  }

  // Restrict the tool to loopback so a mistaken URL cannot create load on a remote service.
  const allowedHosts = new Set(['localhost', '127.0.0.1', '[::1]'])
  if (!['http:', 'https:'].includes(url.protocol) || !allowedHosts.has(url.hostname.toLowerCase())) {
    throw new Error('Load testing is limited to localhost and loopback addresses.')
  }
  if (url.username || url.password || url.pathname !== '/' || url.search || url.hash) {
    throw new Error('--base-url must contain only the local API origin, without credentials or a path.')
  }

  return url.origin
}

function getTargets(branchId, date) {
  // Keep requests on a fixed read-only allowlist; branch-specific routes are included only on request.
  const targets = [
    { path: '/health', name: 'GET /health' },
    { path: '/branches', name: 'GET /branches' },
    { path: '/programs', name: 'GET /programs' },
    { path: '/students?page=1&pageSize=20', name: 'GET /students (page 1)' },
  ]

  if (branchId && date) {
    const encodedBranchId = encodeURIComponent(branchId)
    const encodedDate = encodeURIComponent(date)
    targets.push(
      {
        path: `/students?page=1&pageSize=20&branchId=${encodedBranchId}`,
        name: 'GET /students (selected branch)',
      },
      {
        path: `/branches/${encodedBranchId}/collections?date=${encodedDate}`,
        name: 'GET /branches/{branchId}/collections',
      },
    )
  }

  return targets
}

function sleep(milliseconds) {
  return new Promise((resolve) => setTimeout(resolve, milliseconds))
}

function percentile(sortedValues, fraction) {
  // Use nearest-rank selection so p50/p95 refer to actual observed request latencies.
  if (sortedValues.length === 0) return 0
  const index = Math.max(0, Math.ceil(sortedValues.length * fraction) - 1)
  return sortedValues[index]
}

function formatMilliseconds(value) {
  return `${value.toFixed(1)} ms`
}

function summarize(results, elapsedSeconds, targets) {
  // Summarize completed requests; only HTTP 2xx responses count as successful.
  const successful = results.filter((result) => result.ok)
  const failed = results.filter((result) => !result.ok)
  const latencies = results.map((result) => result.durationMilliseconds).sort((a, b) => a - b)
  const average = latencies.length === 0
    ? 0
    : latencies.reduce((sum, latency) => sum + latency, 0) / latencies.length

  console.log('\nLoad-test summary (read-only)')
  console.log(`Elapsed: ${elapsedSeconds.toFixed(2)} s`)
  console.log(`Requests: ${results.length} | Successful: ${successful.length} | Failed: ${failed.length}`)
  console.log(`Throughput: ${(results.length / elapsedSeconds).toFixed(2)} requests/s`)
  if (latencies.length > 0) {
    console.log(
      `Latency: avg ${formatMilliseconds(average)} | ` +
      `p50 ${formatMilliseconds(percentile(latencies, 0.50))} | ` +
      `p95 ${formatMilliseconds(percentile(latencies, 0.95))} | ` +
      `max ${formatMilliseconds(latencies[latencies.length - 1])}`,
    )
  }

  console.log('\nBy endpoint:')
  for (const target of targets) {
    const endpointResults = results.filter((result) => result.name === target.name)
    const endpointFailures = endpointResults.filter((result) => !result.ok).length
    console.log(
      `  ${target.name}: ${endpointResults.length} requests, ` +
      `${endpointResults.length - endpointFailures} successful, ${endpointFailures} failed`,
    )
  }

  if (failed.length > 0) {
    const failureCounts = new Map()
    for (const result of failed) {
      const key = `${result.name}: ${result.failure}`
      failureCounts.set(key, (failureCounts.get(key) ?? 0) + 1)
    }
    console.log('\nFailures:')
    for (const [failure, count] of failureCounts) {
      console.log(`  ${failure} (${count})`)
    }
  }

  return failed.length === 0
}

async function main() {
  // Resolve and validate the local origin before starting workers or producing any traffic.
  const options = parseArguments(process.argv.slice(2))
  if (options.help) {
    printUsage()
    return
  }

  const apiOrigin = getLocalApiOrigin(options.baseUrl)
  const targets = getTargets(options.branchId, options.date)
  const results = []
  let nextTargetIndex = 0
  const intervalMilliseconds = 1000 / options.requestsPerSecond
  const startedAt = performance.now()
  const deadline = startedAt + options.durationSeconds * 1000
  // All workers share one schedule, so the rate limit is global rather than per worker.
  let nextRequestAt = startedAt

  console.log(`Target: ${apiOrigin}`)
  console.log(
    `Window: ${options.durationSeconds}s | Workers: ${options.concurrency} | ` +
    `Rate cap: ${options.requestsPerSecond} requests/s`,
  )
  console.log(`Read-only endpoints: ${targets.map((target) => target.name).join(', ')}`)

  async function takeRequestSlot() {
    // Workers reserve one start time; unused time does not accumulate into a later burst.
    while (true) {
      const now = performance.now()
      if (now >= deadline) return false
      if (now >= nextRequestAt) {
        // Schedule from the current time to avoid bursts when slow requests finish together.
        nextRequestAt = now + intervalMilliseconds
        return true
      }
      await sleep(Math.min(nextRequestAt - now, deadline - now))
    }
  }

  async function worker() {
    // Each worker makes one request at a time and rotates through the allowlisted routes.
    while (await takeRequestSlot()) {
      const target = targets[nextTargetIndex % targets.length]
      nextTargetIndex += 1
      const requestStartedAt = performance.now()

      try {
        const response = await fetch(new URL(target.path, apiOrigin), {
          method: 'GET',
          headers: { Accept: 'application/json, application/problem+json' },
          // Do not follow redirects, which could send traffic away from the verified local origin.
          redirect: 'manual',
          signal: AbortSignal.timeout(limits.timeoutMilliseconds),
        })
        // Consume the response so measured latency includes the complete bounded-page transfer.
        await response.arrayBuffer()
        results.push({
          name: target.name,
          ok: response.ok,
          durationMilliseconds: performance.now() - requestStartedAt,
          failure: response.ok ? '' : `HTTP ${response.status}`,
        })
      } catch (error) {
        // Record transport and timeout failures without stopping the remaining workers.
        results.push({
          name: target.name,
          ok: false,
          durationMilliseconds: performance.now() - requestStartedAt,
          failure: error instanceof Error ? error.message : String(error),
        })
      }
    }
  }

  // Wait for in-flight requests to finish (or time out) before calculating the final metrics.
  await Promise.all(Array.from({ length: options.concurrency }, () => worker()))
  const elapsedSeconds = (performance.now() - startedAt) / 1000
  const allRequestsSucceeded = summarize(results, elapsedSeconds, targets)
  if (!allRequestsSucceeded) process.exitCode = 1
}

try {
  await main()
} catch (error) {
  // Invalid options or setup failures happen before the request summary can be produced.
  console.error(`Load test could not start: ${error instanceof Error ? error.message : String(error)}`)
  console.error('Use --help to see safe limits and available options.')
  process.exitCode = 1
}
