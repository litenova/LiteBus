using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Commands.Abstractions;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Inbox;

/// <summary>
///     A test command processed through the SQLite inbox.
/// </summary>
internal sealed record SqliteInboxCommand : ICommand
{
    /// <summary>
    ///     Gets the identifier used to verify that the handler ran.
    /// </summary>
    public required Guid OrderId { get; init; }

    /// <summary>
    ///     Gets the optional caller-supplied idempotency key.
    /// </summary>
    public string? IdempotencyKey { get; init; }
}

/// <summary>
///     Captures the commands handled by <see cref="SqliteInboxCommandHandler" />.
/// </summary>
internal sealed class SqliteInboxCommandRecorder
{
    /// <summary>
    ///     The commands recorded during one test.
    /// </summary>
    private readonly List<SqliteInboxCommand> _commands = [];

    /// <summary>
    ///     Gets the commands recorded so far.
    /// </summary>
    public IReadOnlyList<SqliteInboxCommand> Commands => _commands;

    /// <summary>
    ///     Records one handled command.
    /// </summary>
    /// <param name="command">The command to record.</param>
    public void Record(SqliteInboxCommand command)
    {
        _commands.Add(command);
    }
}

/// <summary>
///     Handles <see cref="SqliteInboxCommand" /> by recording it for assertions.
/// </summary>
internal sealed class SqliteInboxCommandHandler : ICommandHandler<SqliteInboxCommand>
{
    /// <summary>
    ///     The recorder that captures handled commands.
    /// </summary>
    private readonly SqliteInboxCommandRecorder _recorder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteInboxCommandHandler" /> class.
    /// </summary>
    /// <param name="recorder">The recorder that captures handled commands.</param>
    public SqliteInboxCommandHandler(SqliteInboxCommandRecorder recorder)
    {
        _recorder = recorder;
    }

    /// <summary>
    ///     Records the command that was dispatched from the inbox.
    /// </summary>
    /// <param name="message">The command to handle.</param>
    /// <param name="cancellationToken">A token that cancels the handler.</param>
    /// <returns>A completed task.</returns>
    public Task HandleAsync(SqliteInboxCommand message, CancellationToken cancellationToken = default)
    {
        _recorder.Record(message);
        return Task.CompletedTask;
    }
}
