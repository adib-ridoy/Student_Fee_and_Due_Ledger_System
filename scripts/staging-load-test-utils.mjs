// Shared staging guards keep fixture setup and payment testing on the same target policy.
export const stagingConfirmation = 'I_CONFIRM_ISOLATED_STAGING_ONLY'

export function requireEnvironmentVariable(name) {
  // Treat missing and whitespace-only configuration as the same setup error.
  const value = process.env[name]?.trim()
  if (!value) {
    throw new Error(`Set ${name} before running this staging load-test tool.`)
  }
  return value
}

export function validateGuid(value, name) {
  // Validate identifiers before using them to build API requests.
  const guidPattern = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i
  if (!guidPattern.test(value)) {
    throw new Error(`${name} must be a GUID.`)
  }
  return value
}

export function getStagingApiOrigin() {
  // Require an explicit opt-in before resolving or contacting the configured target.
  if (process.env.FEE_LEDGER_LOAD_TEST_ENVIRONMENT !== 'isolated-staging') {
    throw new Error('Set FEE_LEDGER_LOAD_TEST_ENVIRONMENT=isolated-staging to continue.')
  }
  if (process.env.FEE_LEDGER_LOAD_TEST_CONFIRMATION !== stagingConfirmation) {
    throw new Error(`Set FEE_LEDGER_LOAD_TEST_CONFIRMATION=${stagingConfirmation} to continue.`)
  }

  const baseUrl = requireEnvironmentVariable('FEE_LEDGER_STAGING_API_URL')
  const approvedHost = requireEnvironmentVariable('FEE_LEDGER_STAGING_API_APPROVED_HOST')
  let url
  try {
    url = new URL(baseUrl)
  } catch {
    throw new Error('FEE_LEDGER_STAGING_API_URL must be an origin URL.')
  }

  // Match the URL to the separately approved host and reject paths or embedded credentials.
  if (!['http:', 'https:'].includes(url.protocol) ||
      url.host.toLowerCase() !== approvedHost.toLowerCase() ||
      url.username ||
      url.password ||
      url.pathname !== '/' ||
      url.search ||
      url.hash) {
    throw new Error(
      'The API URL must be an origin without credentials or a path, and its host must match ' +
      'FEE_LEDGER_STAGING_API_APPROVED_HOST.',
    )
  }

  // Permit HTTP only for loopback; a remote staging service must use HTTPS.
  const isLoopback = ['localhost', '127.0.0.1', '[::1]'].includes(url.hostname.toLowerCase())
  if (url.protocol !== 'https:' && !isLoopback) {
    throw new Error('Remote staging targets must use HTTPS.')
  }

  return url.origin
}

export async function verifyStagingApi(apiOrigin) {
  // Stop before any workload or fixture writes unless the API reports a connected database.
  const response = await fetch(new URL('/health', apiOrigin), {
    method: 'GET',
    headers: { Accept: 'application/json' },
    redirect: 'manual',
    signal: AbortSignal.timeout(5000),
  })

  if (!response.ok) {
    throw new Error(`Staging API health check returned HTTP ${response.status}.`)
  }

  const health = await response.json()
  if (health.status !== 'ok' || health.database !== 'connected') {
    throw new Error('Staging API health check did not confirm a connected database.')
  }
}
