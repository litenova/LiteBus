using LiteBus.Commands.Storage.Sqlite;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite;
using LiteBus.Storage.Testing;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Commands;

/// <summary>
///     Runs the shared idempotency store contract against a file-backed SQLite database.
/// </summary>
public sealed class SqliteIdempotencyStoreContractTests : IdempotencyStoreContractTests, IAsyncLifetime, IDisposable
{
    /// <summary>
    ///     The temporary database disposed after the test class instance finishes.
    /// </summary>
    private SqliteTestDatabase? _database;

    /// <summary>
    ///     The factory shared by stores created within one contract test.
    /// </summary>
    private SqliteConnectionFactory _factory = null!;

    /// <summary>
    ///     The table options used by the store and the expiry hook.
    /// </summary>
    private SqliteIdempotencyStoreOptions _options = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _factory = _database.CreateFactory();
        _options = new SqliteIdempotencyStoreOptions
        {
            ClaimTimeout = TimeSpan.FromMinutes(5)
        };

        await SqliteIdempotencySchema.EnsureAsync(_factory, _options).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override IIdempotencyStore CreateStore()
    {
        return new SqliteIdempotencyStore(_factory, _options);
    }

    /// <inheritdoc />
    protected override async Task ExpireClaimAsync(string key, CancellationToken cancellationToken)
    {
        var tableName = SqliteIdentifier.Quote(_options.TableName);
        var expiredTicks = DateTime.UtcNow.Subtract(_options.ClaimTimeout).Subtract(TimeSpan.FromMinutes(1)).Ticks;

        await _factory.ExecuteWriteAsync(
            async (connection, transaction, ct) =>
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = $"""
                                       UPDATE {tableName}
                                       SET claimed_at = @expiredTicks
                                       WHERE idempotency_key = @key
                                         AND is_completed = 0;
                                       """;
                command.Parameters.AddWithValue("@expiredTicks", expiredTicks);
                command.Parameters.AddWithValue("@key", key);
                await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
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
