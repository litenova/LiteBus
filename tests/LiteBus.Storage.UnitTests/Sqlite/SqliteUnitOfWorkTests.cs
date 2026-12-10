using System;
using System.Data;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.UnitTests.Sqlite;

/// <summary>
///     Verifies immediate transactions, provider exposure, commit notification, and rollback behavior.
/// </summary>
public sealed class SqliteUnitOfWorkTests
{
    /// <summary>
    ///     Verifies that no connection or transaction is exposed before a transaction is begun.
    /// </summary>
    [Fact]
    public void TryGetCurrent_returns_false_before_begin()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        try
        {
            var unitOfWork = new SqliteUnitOfWork(factory);

            unitOfWork.TryGetCurrent(out var connection, out var transaction).Should().BeFalse();
            connection.Should().BeNull();
            transaction.Should().BeNull();
            unitOfWork.Connection.Should().BeNull();
            unitOfWork.Transaction.Should().BeNull();
        }
        finally
        {
            factory.Dispose();
        }
    }

    /// <summary>
    ///     Verifies that begin opens an immediate transaction and is idempotent while it is active.
    /// </summary>
    /// <returns>A task that completes when the transaction has been rolled back.</returns>
    [Fact]
    public async Task BeginAsync_opens_a_transaction_exposed_through_the_provider()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            var unitOfWork = new SqliteUnitOfWork(factory);

            try
            {
                await unitOfWork.BeginAsync().ConfigureAwait(false);

                unitOfWork.TryGetCurrent(out var connection, out var transaction).Should().BeTrue();
                connection!.State.Should().Be(ConnectionState.Open);
                connection.Should().BeSameAs(unitOfWork.Connection);
                transaction.Should().BeSameAs(unitOfWork.Transaction);

                await unitOfWork.BeginAsync().ConfigureAwait(false);
                unitOfWork.Transaction.Should().BeSameAs(transaction);
            }
            finally
            {
                await unitOfWork.RollbackAsync().ConfigureAwait(false);
                await unitOfWork.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that begin takes the writer lock before the first write, as <c>BEGIN IMMEDIATE</c> must.
    /// </summary>
    /// <returns>A task that completes when the contending write has been attempted.</returns>
    [Fact]
    public async Task BeginAsync_acquires_the_writer_lock_before_the_first_write()
    {
        var path = NewDatabasePath();
        var factory = new SqliteConnectionFactory(
            $"Data Source={path}",
            new SqlitePragmaOptions { BusyTimeoutMs = 0 });

        try
        {
            var unitOfWork = new SqliteUnitOfWork(factory);

            try
            {
                await unitOfWork.BeginAsync().ConfigureAwait(false);

                var contender = new SqliteConnection($"Data Source={path}");

                await using (contender.ConfigureAwait(false))
                {
                    await contender.OpenAsync().ConfigureAwait(false);

                    using (var pragmaCommand = contender.CreateCommand())
                    {
                        pragmaCommand.CommandText = "PRAGMA busy_timeout = 0;";
                        await pragmaCommand.ExecuteNonQueryAsync().ConfigureAwait(false);
                    }

                    using var command = contender.CreateCommand();
                    command.CommandTimeout = 1;
                    command.CommandText = "CREATE TABLE contender (id INTEGER PRIMARY KEY);";

                    var act = async () => await command.ExecuteNonQueryAsync().ConfigureAwait(false);

                    await act.Should().ThrowAsync<SqliteException>().ConfigureAwait(false);
                }
            }
            finally
            {
                await unitOfWork.RollbackAsync().ConfigureAwait(false);
                await unitOfWork.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
            SqliteConnection.ClearAllPools();
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Verifies that rollback drops the transaction and leaves no committed row behind.
    /// </summary>
    /// <returns>A task that completes when the rollback has been verified.</returns>
    [Fact]
    public async Task RollbackAsync_clears_pending_state_and_discards_writes()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            await CreateWidgetTableAsync(factory).ConfigureAwait(false);

            var unitOfWork = new SqliteUnitOfWork(factory);

            try
            {
                await unitOfWork.BeginAsync().ConfigureAwait(false);

                unitOfWork.TryGetCurrent(out var connection, out var transaction).Should().BeTrue();
                await InsertWidgetAsync(connection!, transaction!, 1).ConfigureAwait(false);

                await unitOfWork.RollbackAsync().ConfigureAwait(false);

                unitOfWork.TryGetCurrent(out _, out _).Should().BeFalse();
                unitOfWork.Connection.Should().BeNull();
                unitOfWork.Transaction.Should().BeNull();
                (await CountWidgetsAsync(factory).ConfigureAwait(false)).Should().Be(0);
            }
            finally
            {
                await unitOfWork.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that commit and dispose are safe when no transaction was begun.
    /// </summary>
    /// <returns>A task that completes when the no-op calls finish.</returns>
    [Fact]
    public async Task Commit_and_dispose_without_begin_are_no_ops()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            var unitOfWork = new SqliteUnitOfWork(factory);

            await unitOfWork.CommitAsync().ConfigureAwait(false);
            await unitOfWork.RollbackAsync().ConfigureAwait(false);
            unitOfWork.Dispose();
            await unitOfWork.DisposeAsync().ConfigureAwait(false);

            unitOfWork.TryGetCurrent(out _, out _).Should().BeFalse();
        }
    }

    /// <summary>
    ///     Verifies that a successful command commits and notifies registered commit listeners.
    /// </summary>
    /// <returns>A task that completes when the mediation and listener have run.</returns>
    [Fact]
    public async Task Commit_notifies_commit_listeners_after_the_transaction_commits()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            await CreateWidgetTableAsync(factory).ConfigureAwait(false);

            var recorder = new UnitOfWorkCommitRecorder();
            var provider = BuildProvider(factory, recorder);

            await using (provider.ConfigureAwait(false))
            {
                await provider.GetRequiredService<ICommandMediator>()
                    .SendAsync(new WriteWidgetCommand())
                    .ConfigureAwait(false);

                recorder.Count.Should().Be(1);
                recorder.SawCommittedRow.Should().BeTrue();
            }
        }
    }

    /// <summary>
    ///     Verifies that a failed command rolls back and does not notify commit listeners.
    /// </summary>
    /// <returns>A task that completes when the rollback and provider state have been asserted.</returns>
    [Fact]
    public async Task Rollback_does_not_notify_commit_listeners_after_a_handler_failure()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await using (factory.ConfigureAwait(false))
        {
            await CreateWidgetTableAsync(factory).ConfigureAwait(false);

            var recorder = new UnitOfWorkCommitRecorder();
            var provider = BuildProvider(factory, recorder);

            await using (provider.ConfigureAwait(false))
            {
                var act = async () => await provider.GetRequiredService<ICommandMediator>()
                    .SendAsync(new WriteWidgetCommand { ShouldFail = true })
                    .ConfigureAwait(false);

                await act.Should().ThrowAsync<InvalidOperationException>()
                    .WithMessage("handler failed")
                    .ConfigureAwait(false);

                recorder.Count.Should().Be(0);
                provider.GetRequiredService<SqliteUnitOfWork>().TryGetCurrent(out _, out _).Should().BeFalse();
                (await CountWidgetsAsync(factory).ConfigureAwait(false)).Should().Be(0);
            }
        }
    }

    /// <summary>
    ///     Creates the table written by the command used in mediator tests.
    /// </summary>
    /// <param name="factory">The connection factory sharing the in-memory database.</param>
    /// <returns>A task that completes when the table exists.</returns>
    private static async Task CreateWidgetTableAsync(SqliteConnectionFactory factory)
    {
        using var lease = await factory.OpenConnectionAsync().ConfigureAwait(false);
        using var command = lease.Connection.CreateCommand();
        command.CommandText = "CREATE TABLE widgets (id INTEGER PRIMARY KEY);";
        await command.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///     Inserts one widget row on an active ambient transaction.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active SQLite transaction.</param>
    /// <param name="id">The row identifier.</param>
    /// <returns>A task that completes when the row has been inserted.</returns>
    private static async Task InsertWidgetAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        int id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO widgets (id) VALUES (@id);";
        command.Parameters.AddWithValue("@id", id);
        await command.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///     Counts committed widget rows through a fresh connection lease.
    /// </summary>
    /// <param name="factory">The connection factory.</param>
    /// <returns>The number of committed rows.</returns>
    private static async Task<long> CountWidgetsAsync(SqliteConnectionFactory factory)
    {
        using var lease = await factory.OpenConnectionAsync().ConfigureAwait(false);
        using var command = lease.Connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM widgets;";
        var result = await command.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false);
        return Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Builds a minimal LiteBus composition with the SQLite unit of work and one commit listener.
    /// </summary>
    /// <param name="factory">The connection factory used by the unit of work.</param>
    /// <param name="recorder">The recorder shared with the commit listener.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildProvider(
        SqliteConnectionFactory factory,
        UnitOfWorkCommitRecorder recorder)
    {
        var services = new ServiceCollection();
        services.AddSingleton(factory);
        services.AddSingleton(recorder);
        services.AddScoped<ISqliteTransactionProvider>(serviceProvider =>
            serviceProvider.GetRequiredService<SqliteUnitOfWork>());
        services.AddScoped<IUnitOfWorkCommitListener, RecordingCommitListener>();

        return services
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });

                registry.AddCommands(builder =>
                {
                    builder.Register<WriteWidgetCommand>();
                    builder.Register<WriteWidgetCommandHandler>();
                    builder.UseUnitOfWork<SqliteUnitOfWork>();
                });
            })
            .BuildServiceProvider();
    }

    /// <summary>
    ///     Creates a unique path for a temporary SQLite database file.
    /// </summary>
    /// <returns>The absolute path of the temporary database.</returns>
    private static string NewDatabasePath()
    {
        return Path.Combine(Path.GetTempPath(), $"litebus-uow-{Guid.NewGuid():N}.db");
    }

    /// <summary>
    ///     Removes a temporary SQLite database and its WAL sidecar files.
    /// </summary>
    /// <param name="path">The path of the main database file.</param>
    private static void DeleteDatabase(string path)
    {
        string[] candidates = [path, $"{path}-wal", $"{path}-shm"];

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                File.Delete(candidate);
            }
        }
    }
}

/// <summary>
///     Records what the commit listener observed after a mediation.
/// </summary>
internal sealed class UnitOfWorkCommitRecorder
{
    /// <summary>
    ///     Gets the number of times the listener was notified.
    /// </summary>
    public int Count { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether the listener saw the committed row.
    /// </summary>
    public bool SawCommittedRow { get; private set; }

    /// <summary>
    ///     Records one notification.
    /// </summary>
    /// <param name="sawCommittedRow">Whether the row was already committed at notification time.</param>
    public void Record(bool sawCommittedRow)
    {
        Count++;
        SawCommittedRow = sawCommittedRow;
    }
}

/// <summary>
///     A commit listener that checks the committed state before recording the notification.
/// </summary>
internal sealed class RecordingCommitListener : IUnitOfWorkCommitListener
{
    /// <summary>
    ///     The connection factory used to inspect committed rows.
    /// </summary>
    private readonly SqliteConnectionFactory _factory;

    /// <summary>
    ///     The recorder shared with the test.
    /// </summary>
    private readonly UnitOfWorkCommitRecorder _recorder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="RecordingCommitListener" /> class.
    /// </summary>
    /// <param name="factory">The connection factory used to inspect committed rows.</param>
    /// <param name="recorder">The recorder shared with the test.</param>
    public RecordingCommitListener(SqliteConnectionFactory factory, UnitOfWorkCommitRecorder recorder)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(recorder);
        _factory = factory;
        _recorder = recorder;
    }

    /// <inheritdoc />
    public async Task OnCommittedAsync(CancellationToken cancellationToken = default)
    {
        using var lease = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var command = lease.Connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM widgets;";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        var count = Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
        _recorder.Record(count == 1);
    }
}

/// <summary>
///     A command that writes one row inside the ambient SQLite transaction.
/// </summary>
internal sealed class WriteWidgetCommand : ICommand
{
    /// <summary>
    ///     Gets or sets a value indicating whether the handler throws after writing.
    /// </summary>
    public bool ShouldFail { get; init; }
}

/// <summary>
///     Writes a widget row on the ambient SQLite transaction.
/// </summary>
internal sealed class WriteWidgetCommandHandler : ICommandHandler<WriteWidgetCommand>
{
    /// <summary>
    ///     Supplies the ambient SQLite transaction.
    /// </summary>
    private readonly ISqliteTransactionProvider _provider;

    /// <summary>
    ///     Initializes a new instance of the <see cref="WriteWidgetCommandHandler" /> class.
    /// </summary>
    /// <param name="provider">Supplies the ambient SQLite transaction.</param>
    public WriteWidgetCommandHandler(ISqliteTransactionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _provider = provider;
    }

    /// <inheritdoc />
    public async Task HandleAsync(
        WriteWidgetCommand message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (!_provider.TryGetCurrent(out var connection, out var transaction))
        {
            throw new InvalidOperationException("No ambient SQLite transaction was available.");
        }

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO widgets (id) VALUES (1);";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        if (message.ShouldFail)
        {
            throw new InvalidOperationException("handler failed");
        }
    }
}
