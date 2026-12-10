using LiteBus.Commands.Recurring;
using LiteBus.Commands.Recurring.Storage.Sqlite;
using LiteBus.Storage.IntegrationTests.Sqlite.Commands;
using LiteBus.Storage.Sqlite;
using LiteBus.Storage.Testing;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Recurring;

/// <summary>
///     Runs the shared recurring command lease contract against a file-backed SQLite database.
/// </summary>
public sealed class SqliteRecurringCommandLeaseContractTests : RecurringCommandLeaseContractTests, IAsyncLifetime, IDisposable
{
    /// <summary>
    ///     The temporary database disposed after the test class instance finishes.
    /// </summary>
    private SqliteTestDatabase? _database;

    /// <summary>
    ///     The factory shared by lease instances created within one contract test.
    /// </summary>
    private SqliteConnectionFactory _factory = null!;

    /// <summary>
    ///     The timing and table options used by every lease instance.
    /// </summary>
    private SqliteRecurringLeaseOptions _options = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _factory = _database.CreateFactory();
        _options = new SqliteRecurringLeaseOptions
        {
            LeaseDuration = TimeSpan.FromSeconds(2),
            RenewInterval = TimeSpan.FromMilliseconds(100)
        };

        await SqliteRecurringLeaseSchema.EnsureAsync(_factory, _options).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override IRecurringCommandLease CreateLease()
    {
        return new SqliteRecurringCommandLease(_factory, _options);
    }

    /// <inheritdoc />
    protected override async Task ExpireLeaseAsync(string leaseName, CancellationToken cancellationToken)
    {
        var tableName = SqliteIdentifier.Quote(_options.TableName);
        var expiredTicks = DateTime.UtcNow.Subtract(TimeSpan.FromMinutes(1)).Ticks;
        var expiredHolder = "expired-" + Guid.NewGuid().ToString("N");
        await _database!.ExecuteNonQueryAsync(
                $"UPDATE {tableName} SET holder = '{expiredHolder}', expires_at = {expiredTicks} WHERE lease_name = '{leaseName}';",
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async Task WaitForLeaseRenewalAsync(string leaseName, CancellationToken cancellationToken)
    {
        var tableName = SqliteIdentifier.Quote(_options.TableName);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        var sql = $"SELECT COUNT(*) FROM {tableName} WHERE lease_name = '{leaseName}' AND renewed_at > acquired_at;";

        while (true)
        {
            linked.Token.ThrowIfCancellationRequested();
            var renewed = await _database!.ExecuteScalarAsync(sql, linked.Token).ConfigureAwait(false);
            if (Convert.ToInt64(renewed, System.Globalization.CultureInfo.InvariantCulture) == 1)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(10), linked.Token).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _factory?.Dispose();
        _factory = null!;
        _database?.Dispose();
        _database = null;
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync().ConfigureAwait(false);
            _factory = null!;
        }

        if (_database is not null)
        {
            await _database.DisposeAsync().ConfigureAwait(false);
            _database = null;
        }
    }
}
