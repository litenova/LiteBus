using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.Sqlite;
using LiteBus.Storage.Sqlite.Exceptions;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.UnitTests.Sqlite;

/// <summary>
///     Verifies bounded retry behavior for transient SQLite lock contention.
/// </summary>
public sealed class SqliteRetryExecutorTests
{
    /// <summary>
    ///     Verifies that a busy database is retried until the operation succeeds.
    /// </summary>
    /// <returns>A task that completes when the retried operation succeeds.</returns>
    [Fact]
    public async Task SQLITE_BUSY_is_retried_until_the_operation_succeeds()
    {
        var options = FastOptions();
        var attempts = 0;

        var result = await SqliteRetryExecutor.ExecuteAsync(
                _ =>
                {
                    attempts++;
                    return attempts < 3
                        ? Task.FromException<int>(Busy())
                        : Task.FromResult(7);
                },
                options,
                CancellationToken.None)
            .ConfigureAwait(false);

        result.Should().Be(7);
        attempts.Should().Be(3);
    }

    /// <summary>
    ///     Verifies that a locked table is retried until the operation succeeds.
    /// </summary>
    /// <returns>A task that completes when the retried operation succeeds.</returns>
    [Fact]
    public async Task SQLITE_LOCKED_is_retried_until_the_operation_succeeds()
    {
        var options = FastOptions();
        var attempts = 0;

        var result = await SqliteRetryExecutor.ExecuteAsync(
                _ =>
                {
                    attempts++;
                    return attempts == 1
                        ? Task.FromException<string>(Locked())
                        : Task.FromResult("ok");
                },
                options,
                CancellationToken.None)
            .ConfigureAwait(false);

        result.Should().Be("ok");
        attempts.Should().Be(2);
    }

    /// <summary>
    ///     Verifies that a persistent lock ends as a timeout after the configured number of attempts.
    /// </summary>
    /// <returns>A task that completes when the retry budget is exhausted.</returns>
    [Fact]
    public async Task Persistent_locking_ends_as_a_timeout_after_the_retry_budget()
    {
        var options = FastOptions() with { MaxRetryAttempts = 2 };
        var attempts = 0;

        var act = async () => await SqliteRetryExecutor.ExecuteAsync<int>(
                _ =>
                {
                    attempts++;
                    return Task.FromException<int>(Busy());
                },
                options,
                CancellationToken.None)
            .ConfigureAwait(false);

        var failure = await act.Should().ThrowAsync<SqliteStorageTimeoutException>().ConfigureAwait(false);

        attempts.Should().Be(3);
        failure.Which.InnerException.Should().BeOfType<SqliteException>();
        failure.Which.Message.Should().Contain("after 3 attempts");
    }

    /// <summary>
    ///     Verifies that a constraint violation is not retried.
    /// </summary>
    /// <returns>A task that completes when the violation propagates.</returns>
    [Fact]
    public async Task Constraint_violations_are_not_retried()
    {
        var options = FastOptions();
        var attempts = 0;

        var act = async () => await SqliteRetryExecutor.ExecuteAsync<int>(
                _ =>
                {
                    attempts++;
                    return Task.FromException<int>(new SqliteException("UNIQUE constraint failed", 19, 2067));
                },
                options,
                CancellationToken.None)
            .ConfigureAwait(false);

        await act.Should().ThrowAsync<SqliteException>().ConfigureAwait(false);
        attempts.Should().Be(1);
    }

    /// <summary>
    ///     Verifies that an operation fault other than a transient lock is not retried.
    /// </summary>
    /// <returns>A task that completes when the fault propagates.</returns>
    [Fact]
    public async Task Unrelated_operation_faults_are_not_retried()
    {
        var options = FastOptions();
        var attempts = 0;

        var act = async () => await SqliteRetryExecutor.ExecuteAsync<int>(
                _ =>
                {
                    attempts++;
                    return Task.FromException<int>(new InvalidOperationException("boom"));
                },
                options,
                CancellationToken.None)
            .ConfigureAwait(false);

        await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
        attempts.Should().Be(1);
    }

    /// <summary>
    ///     Verifies that a cancelled token stops the executor before it invokes the operation.
    /// </summary>
    /// <returns>A task that completes when cancellation is observed.</returns>
    [Fact]
    public async Task A_precancelled_token_prevents_the_first_attempt()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var attempts = 0;

        var act = async () => await SqliteRetryExecutor.ExecuteAsync(
                _ =>
                {
                    attempts++;
                    return Task.FromResult(1);
                },
                FastOptions(),
                cancellation.Token)
            .ConfigureAwait(false);

        await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
        attempts.Should().Be(0);
    }

    /// <summary>
    ///     Verifies that cancellation during the backoff window stops retrying.
    /// </summary>
    /// <returns>A task that completes when cancellation is observed.</returns>
    [Fact]
    public async Task Cancellation_during_backoff_stops_retrying()
    {
        using var cancellation = new CancellationTokenSource();
        var options = FastOptions() with { InitialRetryDelay = TimeSpan.FromSeconds(30) };
        var attempts = 0;

        var act = async () => await SqliteRetryExecutor.ExecuteAsync<int>(
                _ =>
                {
                    attempts++;
                    cancellation.Cancel();
                    return Task.FromException<int>(Busy());
                },
                options,
                cancellation.Token)
            .ConfigureAwait(false);

        await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
        attempts.Should().Be(1);
    }

    /// <summary>
    ///     Verifies the transient-lock predicate for the relevant SQLite error codes.
    /// </summary>
    [Fact]
    public void IsTransientLock_recognizes_only_busy_and_locked()
    {
        SqliteRetryExecutor.IsTransientLock(Busy()).Should().BeTrue();
        SqliteRetryExecutor.IsTransientLock(Locked()).Should().BeTrue();
        SqliteRetryExecutor.IsTransientLock(new SqliteException("constraint", 19, 2067)).Should().BeFalse();

        var nullException = () => SqliteRetryExecutor.IsTransientLock(null!);
        nullException.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Creates retry options with negligible delays so tests stay fast.
    /// </summary>
    /// <returns>The configured pragma options.</returns>
    private static SqlitePragmaOptions FastOptions()
    {
        return new SqlitePragmaOptions
        {
            MaxRetryAttempts = 6,
            InitialRetryDelay = TimeSpan.FromMilliseconds(1),
            MaxRetryDelay = TimeSpan.FromMilliseconds(2)
        };
    }

    /// <summary>
    ///     Creates a SQLite busy exception.
    /// </summary>
    /// <returns>The SQLite exception.</returns>
    private static SqliteException Busy()
    {
        return new SqliteException("database is locked", SqliteRetryExecutor.SqliteBusy, 5);
    }

    /// <summary>
    ///     Creates a SQLite locked exception.
    /// </summary>
    /// <returns>The SQLite exception.</returns>
    private static SqliteException Locked()
    {
        return new SqliteException("database table is locked", SqliteRetryExecutor.SqliteLocked, 6);
    }
}
