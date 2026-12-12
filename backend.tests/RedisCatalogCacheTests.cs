using System.Net;
using System.Net.Sockets;
using backend.Application.Services;
using backend.Contracts.Branches;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;

namespace backend.tests;

// Runs against an explicitly supplied disposable Redis instance, using test-specific keys only.
public sealed class RedisCatalogCacheTests : IAsyncLifetime
{
    private readonly string _prefix = $"fee-ledger-test:{Guid.NewGuid():N}";
    private ConnectionMultiplexer? _connection;
    private RedisCatalogCache? _cache;

    public async Task InitializeAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("FEE_LEDGER_TEST_REDIS")
            ?? throw new InvalidOperationException("Set FEE_LEDGER_TEST_REDIS to a disposable Redis instance.");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Redis"] = connectionString,
            ["Redis:KeyPrefix"] = _prefix
        }).Build();
        _connection = await ConnectionMultiplexer.ConnectAsync(connectionString);
        _cache = new RedisCatalogCache(configuration, NullLogger<RedisCatalogCache>.Instance);
    }

    public async Task DisposeAsync()
    {
        _cache?.Dispose();
        if (_connection is not null)
        {
            await _connection.GetDatabase().KeyDeleteAsync(
            [
                $"{_prefix}:branches:data",
                $"{_prefix}:branches:version"
            ]);
            _connection.Dispose();
        }
    }

    [RedisFact]
    public async Task ReusesListThenInvalidationLoadsTheNewValue()
    {
        var cache = _cache!;
        var calls = 0;
        var original = new BranchResponse(Guid.NewGuid(), "Original", "01");
        var updated = new BranchResponse(Guid.NewGuid(), "Updated", "02");

        Task<IReadOnlyList<BranchResponse>> Load(CancellationToken _) =>
            Task.FromResult<IReadOnlyList<BranchResponse>>([++calls == 1 ? original : updated]);

        Assert.Equal(original, Assert.Single(await cache.GetOrCreateAsync("branches", Load, CancellationToken.None)));
        Assert.Equal(original, Assert.Single(await cache.GetOrCreateAsync("branches", Load, CancellationToken.None)));
        Assert.Equal(1, calls);
        var ttl = await _connection!.GetDatabase().KeyTimeToLiveAsync($"{_prefix}:branches:data");
        Assert.NotNull(ttl);
        Assert.InRange(ttl.Value.TotalSeconds, 0, 30);

        await cache.InvalidateAsync("branches");
        Assert.Equal(updated, Assert.Single(await cache.GetOrCreateAsync("branches", Load, CancellationToken.None)));
        Assert.Equal(2, calls);
    }

    [RedisFact]
    public async Task InvalidationPreventsAnOlderInFlightQueryFromRepopulatingCache()
    {
        var cache = _cache!;
        var queryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completeQuery = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldBranch = new BranchResponse(Guid.NewGuid(), "Old", "01");
        var newBranch = new BranchResponse(Guid.NewGuid(), "New", "02");

        async Task<IReadOnlyList<BranchResponse>> SlowQuery(CancellationToken _)
        {
            queryStarted.SetResult();
            await completeQuery.Task;
            return [oldBranch];
        }

        var oldRead = cache.GetOrCreateAsync("branches", SlowQuery, CancellationToken.None);
        await queryStarted.Task;
        await cache.InvalidateAsync("branches");
        completeQuery.SetResult();
        Assert.Equal(oldBranch, Assert.Single(await oldRead));

        Task<IReadOnlyList<BranchResponse>> NewQuery(CancellationToken _) =>
            Task.FromResult<IReadOnlyList<BranchResponse>>([newBranch]);
        Assert.Equal(newBranch, Assert.Single(await cache.GetOrCreateAsync("branches", NewQuery, CancellationToken.None)));
        Assert.Equal(newBranch, Assert.Single(await cache.GetOrCreateAsync<BranchResponse>(
            "branches", _ => throw new InvalidOperationException("Expected a cache hit."), CancellationToken.None)));
    }
}

public sealed class RedisUnavailableTests
{
    [Fact]
    public async Task UnavailableRedisFallsBackToDatabaseAndDoesNotFailInvalidation()
    {
        // Reserve a loopback port without responding as Redis, avoiding external services.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Redis"] = $"127.0.0.1:{port}"
        }).Build();
        using var cache = new RedisCatalogCache(configuration, NullLogger<RedisCatalogCache>.Instance);
        var expected = new BranchResponse(Guid.NewGuid(), "Database branch", "01");
        var calls = 0;
        Task<IReadOnlyList<BranchResponse>> Load(CancellationToken _)
        {
            calls++;
            return Task.FromResult<IReadOnlyList<BranchResponse>>([expected]);
        }

        Assert.Equal(expected, Assert.Single(await cache.GetOrCreateAsync("branches", Load, CancellationToken.None)));
        Assert.Equal(1, calls);
        await cache.InvalidateAsync("branches");
    }
}

internal sealed class RedisFactAttribute : FactAttribute
{
    public RedisFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FEE_LEDGER_TEST_REDIS")))
        {
            Skip = "Set FEE_LEDGER_TEST_REDIS to run the Redis integration tests.";
        }
    }
}
