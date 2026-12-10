# Capture PostgreSQL activity and cumulative database counters alongside the API workload.
param(
    [ValidateRange(60, 300)]
    [int]$DurationSeconds = 75,
    [ValidateRange(1, 30)]
    [int]$SampleIntervalSeconds = 5,
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$requiredConfirmation = 'I_CONFIRM_ISOLATED_STAGING_ONLY'

if ($env:FEE_LEDGER_LOAD_TEST_ENVIRONMENT -ne 'isolated-staging') {
    throw 'Set FEE_LEDGER_LOAD_TEST_ENVIRONMENT=isolated-staging to continue.'
}
if ($env:FEE_LEDGER_LOAD_TEST_CONFIRMATION -ne $requiredConfirmation) {
    throw "Set FEE_LEDGER_LOAD_TEST_CONFIRMATION=$requiredConfirmation to continue."
}

# Require metrics connection settings in this PowerShell session.
$requiredVariables = @(
    'FEE_LEDGER_STAGING_METRICS_HOST',
    'FEE_LEDGER_STAGING_METRICS_PORT',
    'FEE_LEDGER_STAGING_METRICS_DATABASE',
    'FEE_LEDGER_STAGING_METRICS_USER',
    'FEE_LEDGER_STAGING_METRICS_PASSWORD'
)
foreach ($name in $requiredVariables) {
    if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($name))) {
        throw "Set $name in this PowerShell session."
    }
}

$databaseName = $env:FEE_LEDGER_STAGING_METRICS_DATABASE
# Do not sample common development or default databases, even with staging confirmation set.
if ($databaseName -in @('student_fee_ledger', 'student_fee_ledger_tests', 'postgres')) {
    throw "Refusing to sample the non-staging database '$databaseName'."
}

$psql = Get-Command psql -ErrorAction Stop
# Pass connection settings through libpq environment variables instead of command-line arguments.
$env:PGHOST = $env:FEE_LEDGER_STAGING_METRICS_HOST
$env:PGPORT = $env:FEE_LEDGER_STAGING_METRICS_PORT
$env:PGDATABASE = $databaseName
$env:PGUSER = $env:FEE_LEDGER_STAGING_METRICS_USER
$env:PGPASSWORD = $env:FEE_LEDGER_STAGING_METRICS_PASSWORD
$env:PGSSLMODE = if ([string]::IsNullOrWhiteSpace($env:FEE_LEDGER_STAGING_METRICS_SSLMODE)) {
    'require'
} else {
    $env:FEE_LEDGER_STAGING_METRICS_SSLMODE
}

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
# Keep generated samples with other local test artifacts unless an output path is supplied.
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $OutputPath = Join-Path $repositoryRoot "load-test-results\postgres-metrics-$timestamp.csv"
}
$resolvedOutputPath = [System.IO.Path]::GetFullPath($OutputPath)
[System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($resolvedOutputPath)) | Out-Null
Set-Content -Path $resolvedOutputPath -Value `
    'sampled_at_utc,database_name,num_backends,active_backends,lock_waiters,idle_in_transaction,xact_commit,xact_rollback,deadlocks,tuples_inserted,blocks_read,blocks_hit' `
    -Encoding ASCII

# Take a point-in-time activity snapshot together with cumulative counters for this database.
$query = @'
SELECT
    (clock_timestamp() AT TIME ZONE 'UTC')::text || 'Z',
    current_database(),
    database_stats.numbackends,
    activity_stats.active_backends,
    activity_stats.lock_waiters,
    activity_stats.idle_in_transaction,
    database_stats.xact_commit,
    database_stats.xact_rollback,
    database_stats.deadlocks,
    database_stats.tup_inserted,
    database_stats.blks_read,
    database_stats.blks_hit
FROM pg_stat_database AS database_stats
CROSS JOIN LATERAL (
    SELECT
        count(*) FILTER (WHERE state = 'active') AS active_backends,
        count(*) FILTER (WHERE wait_event_type = 'Lock') AS lock_waiters,
        count(*) FILTER (WHERE state = 'idle in transaction') AS idle_in_transaction
    FROM pg_stat_activity
    WHERE datname = current_database()
) AS activity_stats
WHERE database_stats.datname = current_database();
'@

$deadline = (Get-Date).AddSeconds($DurationSeconds)
while ((Get-Date) -lt $deadline) {
    # Fail on query errors; otherwise wait only the remaining interval to keep sampling cadence steady.
    $sampleStartedAt = Get-Date
    $sampleOutput = & $psql.Source --no-psqlrc --quiet --tuples-only --csv --command $query 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "PostgreSQL metrics query failed: $($sampleOutput -join ' ')"
    }

    $sample = ($sampleOutput | Out-String).Trim()
    if ([string]::IsNullOrWhiteSpace($sample)) {
        throw 'PostgreSQL metrics query returned no sample.'
    }
    Add-Content -Path $resolvedOutputPath -Value $sample -Encoding ASCII

    $remainingMilliseconds = ($SampleIntervalSeconds * 1000) -
        ((Get-Date) - $sampleStartedAt).TotalMilliseconds
    if ($remainingMilliseconds -gt 0) {
        Start-Sleep -Milliseconds ([int]$remainingMilliseconds)
    }
}

Write-Output "Database samples saved to $resolvedOutputPath"
