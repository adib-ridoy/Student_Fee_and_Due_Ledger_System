using backend.Data;
using Microsoft.EntityFrameworkCore;

namespace backend.tests;

// Coordinates schema setup for service and HTTP tests sharing the same disposable test database.
internal static class LedgerTestDatabase
{
    private static readonly SemaphoreSlim MigrationLock = new(1, 1);
    private static bool _migrationsApplied;

    public static async Task EnsureMigratedAsync(
        FeeLedgerDbContext dbContext,
        CancellationToken cancellationToken = default)
    {
        // Test classes may start in parallel; serialize the first migration to avoid schema races.
        await MigrationLock.WaitAsync(cancellationToken);
        try
        {
            if (_migrationsApplied)
            {
                return;
            }

            await dbContext.Database.MigrateAsync(cancellationToken);
            _migrationsApplied = true;
        }
        finally
        {
            MigrationLock.Release();
        }
    }
}
