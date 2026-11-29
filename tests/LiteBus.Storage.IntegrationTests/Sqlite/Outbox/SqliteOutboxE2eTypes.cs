using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events.Abstractions;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Outbox;

/// <summary>
///     A test event published through the SQLite outbox.
/// </summary>
internal sealed record SqliteOutboxEvent
{
    /// <summary>
    ///     Gets the identifier used to verify delivery.
    /// </summary>
    public required Guid OrderId { get; init; }
}

/// <summary>
///     Captures the events published by <see cref="SqliteOutboxEventHandler" />.
/// </summary>
internal sealed class SqliteOutboxEventRecorder
{
    /// <summary>
    ///     The events recorded during one test.
    /// </summary>
    private readonly List<SqliteOutboxEvent> _events = [];

    /// <summary>
    ///     Gets the events recorded so far.
    /// </summary>
    public IReadOnlyList<SqliteOutboxEvent> Events => _events;

    /// <summary>
    ///     Records one published event.
    /// </summary>
    /// <param name="event">The event to record.</param>
    public void Record(SqliteOutboxEvent @event)
    {
        _events.Add(@event);
    }
}

/// <summary>
///     Handles <see cref="SqliteOutboxEvent" /> by recording it for assertions.
/// </summary>
internal sealed class SqliteOutboxEventHandler : IEventHandler<SqliteOutboxEvent>
{
    /// <summary>
    ///     The recorder that captures handled events.
    /// </summary>
    private readonly SqliteOutboxEventRecorder _recorder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteOutboxEventHandler" /> class.
    /// </summary>
    /// <param name="recorder">The recorder that captures handled events.</param>
    public SqliteOutboxEventHandler(SqliteOutboxEventRecorder recorder)
    {
        _recorder = recorder;
    }

    /// <summary>
    ///     Records the event that was published through the outbox.
    /// </summary>
    /// <param name="message">The published event.</param>
    /// <param name="cancellationToken">A token that cancels the handler.</param>
    /// <returns>A completed task.</returns>
    public Task HandleAsync(SqliteOutboxEvent message, CancellationToken cancellationToken = default)
    {
        _recorder.Record(message);
        return Task.CompletedTask;
    }
}
