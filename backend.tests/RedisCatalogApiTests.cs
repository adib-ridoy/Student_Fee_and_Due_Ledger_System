using System.Net;
using System.Net.Http.Json;
using backend.Contracts.Branches;
using backend.Contracts.Courses;
using backend.Contracts.Programs;
using backend.Data;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace backend.tests;

public sealed class RedisCatalogApiTests : IAsyncLifetime
{
    private readonly string _prefix = $"fee-ledger-api-test:{Guid.NewGuid():N}";
    private LedgerApiWebApplicationFactory? _factory;
    private HttpClient? _client;
    private ConnectionMultiplexer? _redis;
    private Guid? _branchId;

    public async Task InitializeAsync()
    {
        var redisConnection = Environment.GetEnvironmentVariable("FEE_LEDGER_TEST_REDIS")
            ?? throw new InvalidOperationException("Set FEE_LEDGER_TEST_REDIS to a disposable Redis instance.");
        _redis = await ConnectionMultiplexer.ConnectAsync(redisConnection);
        _factory = new LedgerApiWebApplicationFactory(redisConnection, _prefix);
        _client = _factory.CreateTestClient();
        await using var scope = _factory.Services.CreateAsyncScope();
        await LedgerTestDatabase.EnsureMigratedAsync(scope.ServiceProvider.GetRequiredService<FeeLedgerDbContext>());
    }

    public async Task DisposeAsync()
    {
        if (_branchId is { } branchId && _factory is not null)
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            await LedgerApiTests.RemoveBranchGraphsAsync(
                scope.ServiceProvider.GetRequiredService<FeeLedgerDbContext>(), [branchId]);
        }

        _client?.Dispose();
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        if (_redis is not null)
        {
            await _redis.GetDatabase().KeyDeleteAsync(
            [
                $"{_prefix}:branches:data", $"{_prefix}:branches:version",
                $"{_prefix}:programs:data", $"{_prefix}:programs:version"
            ]);
            _redis.Dispose();
        }
    }

    [RedisFact]
    public async Task CatalogWritesInvalidateTheAppropriateLists()
    {
        var client = _client!;
        var redis = _redis!.GetDatabase();
        using (var response = await client.GetAsync("/branches"))
        {
            response.EnsureSuccessStatusCode();
        }
        Assert.True(await redis.KeyExistsAsync($"{_prefix}:branches:data"));

        using var createdBranch = await client.PostAsJsonAsync(
            "/branches", new CreateBranchRequest { Name = $"Redis test {Guid.NewGuid():N}" });
        Assert.Equal(HttpStatusCode.Created, createdBranch.StatusCode);
        var branch = await createdBranch.Content.ReadFromJsonAsync<BranchResponse>()
            ?? throw new InvalidOperationException("Branch response was empty.");
        _branchId = branch.Id;
        Assert.False(await redis.KeyExistsAsync($"{_prefix}:branches:data"));
        var branches = await client.GetFromJsonAsync<List<BranchResponse>>("/branches");
        Assert.Contains(branches!, item => item.Id == branch.Id);

        using (var response = await client.GetAsync("/programs"))
        {
            response.EnsureSuccessStatusCode();
        }
        Assert.True(await redis.KeyExistsAsync($"{_prefix}:programs:data"));
        using var createdProgram = await client.PostAsJsonAsync("/programs", new CreateProgramRequest
        {
            BranchId = branch.Id,
            Name = "Redis test program",
            Courses = [new CreateProgramCourseRequest { Name = "Test course", CurrentFee = 100 }]
        });
        Assert.Equal(HttpStatusCode.Created, createdProgram.StatusCode);
        var program = await createdProgram.Content.ReadFromJsonAsync<ProgramResponse>()
            ?? throw new InvalidOperationException("Program response was empty.");
        Assert.False(await redis.KeyExistsAsync($"{_prefix}:programs:data"));

        var programs = await client.GetFromJsonAsync<List<ProgramResponse>>("/programs");
        Assert.Contains(programs!, item => item.Id == program.Id);
        using var updatedCourse = await client.PatchAsJsonAsync(
            $"/courses/{Assert.Single(program.Courses).Id}", new UpdateCourseFeeRequest { CurrentFee = 250 });
        Assert.Equal(HttpStatusCode.OK, updatedCourse.StatusCode);
        Assert.False(await redis.KeyExistsAsync($"{_prefix}:programs:data"));
        programs = await client.GetFromJsonAsync<List<ProgramResponse>>("/programs");
        Assert.Equal(250, Assert.Single(Assert.Single(programs!, item => item.Id == program.Id).Courses).CurrentFee);
    }
}
