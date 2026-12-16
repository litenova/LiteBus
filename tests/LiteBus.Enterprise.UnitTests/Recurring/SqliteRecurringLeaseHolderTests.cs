using AwesomeAssertions;
using LiteBus.Commands.Recurring.Storage.Sqlite;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Enterprise.UnitTests.Recurring;

/// <summary>
///     Verifies that each SQLite recurring lease acquisition receives its own holder identity.
/// </summary>
public sealed class SqliteRecurringLeaseHolderTests
{
    /// <summary>
    ///     Verifies that disposing an expired handle does not delete the row of a later handle from the same service.
    /// </summary>
    [Fact]
    public async Task DisposingExpiredHandle_DoesNotDeleteReacquiredLease()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"litebus-recurring-holder-{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={dbPath}";
        var options = new SqliteRecurringLeaseOptions { LeaseDuration = TimeSpan.FromMinutes(5) };

        using var factory = new SqliteConnectionFactory(connectionString);
        await SqliteRecurringLeaseSchema.EnsureAsync(factory, options, CancellationToken.None).ConfigureAwait(false);

        var lease = new SqliteRecurringCommandLease(factory, options);
        var first = await lease.TryAcquireAsync("holder-test-lease", CancellationToken.None).ConfigureAwait(false);
        first.Should().NotBeNull();

        await ExpireLeaseRowAsync(connectionString).ConfigureAwait(false);

        var second = await lease.TryAcquireAsync("holder-test-lease", CancellationToken.None).ConfigureAwait(false);
        second.Should().NotBeNull();

        await first!.DisposeAsync().ConfigureAwait(false);

        var third = await lease.TryAcquireAsync("holder-test-lease", CancellationToken.None).ConfigureAwait(false);
        third.Should().BeNull();

        await second!.DisposeAsync().ConfigureAwait(false);
        File.Delete(dbPath);
    }

    /// <summary>
    ///     Forces the stored lease row to look expired without disposing its handle.
    /// </summary>
    /// <param name="connectionString">The SQLite connection string for the test database.</param>
    /// <returns>A task that completes when the row expiry has been forced into the past.</returns>
    private static async Task ExpireLeaseRowAsync(string connectionString)
    {
        using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(CancellationToken.None).ConfigureAwait(false);

        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE litebus_recurring_leases SET expires_at = 0;";
        await command.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
    }
}
