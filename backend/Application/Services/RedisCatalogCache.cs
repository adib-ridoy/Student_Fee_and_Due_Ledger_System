using System.Net.Sockets;
using System.Text.Json;
using StackExchange.Redis;

namespace backend.Application.Services;

/// <summary>Stores short-lived catalog lists in Redis; PostgreSQL remains authoritative.</summary>
public sealed class RedisCatalogCache : IDisposable
{
    private const int CacheLifetimeSeconds = 30;
    private const string StoreIfUnchanged = """
        if (redis.call('GET', KEYS[1]) or '') == ARGV[1] then
            return redis.call('SET', KEYS[2], ARGV[2], 'PX', ARGV[3])
        end
        return false
        """;
    private const string InvalidateScript = """
        redis.call('SET', KEYS[1], ARGV[1])
        return redis.call('DEL', KEYS[2])
        """;

    private readonly ConfigurationOptions _options;
    private readonly string _keyPrefix;
    private readonly ILogger<RedisCatalogCache> _logger;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);
    private ConnectionMultiplexer? _connection;

    public RedisCatalogCache(IConfiguration configuration, ILogger<RedisCatalogCache> logger)
    {
        var connectionString = configuration.GetConnectionString("Redis")
            ?? throw new InvalidOperationException("Redis connection string is required.");
        _options = ConfigurationOptions.Parse(connectionString);
        _options.AbortOnConnectFail = false;
        _options.ConnectTimeout = 1000;
        _options.AsyncTimeout = 1000;
        _options.SyncTimeout = 1000;
        _options.ConnectRetry = 1;
        _options.BacklogPolicy = BacklogPolicy.FailFast;
        _keyPrefix = configuration["Redis:KeyPrefix"] ?? "fee-ledger:catalog:v1";
        if (string.IsNullOrWhiteSpace(_keyPrefix))
        {
            throw new InvalidOperationException("Redis:KeyPrefix cannot be empty.");
        }

        _logger = logger;
    }

    public async Task<IReadOnlyList<T>> GetOrCreateAsync<T>(
        string listName,
        Func<CancellationToken, Task<IReadOnlyList<T>>> loadFromDatabase,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var database = await GetDatabaseAsync(cancellationToken);
        RedisValue version = RedisValue.Null;
        var cacheReadSucceeded = false;
        var expiresAt = DateTimeOffset.UtcNow.AddSeconds(CacheLifetimeSeconds);

        if (database is not null)
        {
            try
            {
                // Read the version and list together so an invalidation cannot occur between them.
                var values = await database.StringGetAsync([VersionKey(listName), DataKey(listName)]);
                version = values[0];
                cacheReadSucceeded = true;
                if (values[1].HasValue)
                {
                    var cached = JsonSerializer.Deserialize<List<T>>(values[1].ToString());
                    if (cached is not null)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        return cached;
                    }

                    _logger.LogWarning("Redis catalog list {ListName} contained null JSON.", listName);
                }
            }
            catch (RedisException exception)
            {
                _logger.LogWarning(exception, "Could not read Redis catalog list {ListName}; using PostgreSQL.", listName);
            }
            catch (JsonException exception)
            {
                _logger.LogWarning(exception, "Redis catalog list {ListName} contained invalid JSON; using PostgreSQL.", listName);
            }
        }

        // A missing or unreadable cache entry falls back to the original PostgreSQL query.
        var result = await loadFromDatabase(cancellationToken);
        var remaining = expiresAt - DateTimeOffset.UtcNow;
        if (database is not null && cacheReadSucceeded && remaining.TotalMilliseconds >= 1)
        {
            try
            {
                // A concurrent invalidation changes the version, preventing an old query from repopulating the cache.
                await database.ScriptEvaluateAsync(
                    StoreIfUnchanged,
                    [VersionKey(listName), DataKey(listName)],
                    [version.HasValue ? version : "", JsonSerializer.Serialize(result), (long)remaining.TotalMilliseconds]);
            }
            catch (RedisException exception)
            {
                _logger.LogWarning(exception, "Could not cache catalog list {ListName} in Redis.", listName);
            }
        }

        return result;
    }

    public async Task InvalidateAsync(string listName)
    {
        // A committed write must still attempt invalidation if the HTTP client disconnects.
        var database = await GetDatabaseAsync(CancellationToken.None);
        if (database is null)
        {
            _logger.LogWarning(
                "Could not invalidate Redis catalog list {ListName}; it can remain stale until expiry.",
                listName);
            return;
        }

        try
        {
            await database.ScriptEvaluateAsync(
                InvalidateScript,
                [VersionKey(listName), DataKey(listName)],
                [Guid.NewGuid().ToString("N")]);
        }
        catch (RedisException exception)
        {
            _logger.LogWarning(
                exception,
                "Could not invalidate Redis catalog list {ListName}; it can remain stale until expiry.",
                listName);
        }
    }

    private async Task<IDatabase?> GetDatabaseAsync(CancellationToken cancellationToken)
    {
        if (_connection is not null)
        {
            return _connection.GetDatabase();
        }

        await _connectionLock.WaitAsync(cancellationToken);
        try
        {
            if (_connection is null)
            {
                try
                {
                    _connection = await ConnectionMultiplexer.ConnectAsync(_options);
                }
                catch (Exception exception) when (exception is RedisException or SocketException or TimeoutException)
                {
                    _logger.LogWarning(exception, "Could not connect to Redis; using PostgreSQL.");
                    return null;
                }
            }

            return _connection.GetDatabase();
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    private RedisKey VersionKey(string listName) => $"{_keyPrefix}:{listName}:version";
    private RedisKey DataKey(string listName) => $"{_keyPrefix}:{listName}:data";

    public void Dispose()
    {
        _connection?.Dispose();
        _connectionLock.Dispose();
    }
}
