using System.Text.Json;
using LiteBus.Projections.Storage.Marten;
using Marten.Exceptions;

namespace LiteBus.Storage.UnitTests.Projections.Marten;

/// <summary>
///     In-memory stand-in for the Marten database behind the projection transaction runner tests.
/// </summary>
public sealed class FakeMartenProjectionDatabase
{
    private static readonly JsonSerializerOptions Cloner = new();

    private readonly Dictionary<string, MartenProcessedProjectionEvent> markers = new(StringComparer.Ordinal);

    private readonly Dictionary<string, StoredRow> rows = new(StringComparer.Ordinal);

    private readonly Queue<Exception> saveFailures = new();

    /// <summary>
    ///     Gets the committed deduplication markers.
    /// </summary>
    public IReadOnlyList<MartenProcessedProjectionEvent> Markers
    {
        get { return this.markers.Values.Select(CloneMarker).ToArray(); }
    }

    /// <summary>
    ///     Gets the committed read-model row documents.
    /// </summary>
    public IReadOnlyList<MartenProjectionDocument> Rows
    {
        get { return this.rows.Values.Select(stored => CloneRow(stored.Document)).ToArray(); }
    }

    /// <summary>
    ///     Gets or sets the callback the next session commit runs before applying, used to simulate a concurrent
    ///     committer winning the race.
    /// </summary>
    public Action<FakeMartenProjectionDatabase>? OnSaving { get; set; }

    /// <summary>
    ///     Queues one failure for the next session commit to throw.
    /// </summary>
    /// <param name="failure">The failure the next commit throws instead of applying.</param>
    public void FailNextSave(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        this.saveFailures.Enqueue(failure);
    }

    /// <summary>
    ///     Throws the next queued commit failure when one was queued.
    /// </summary>
    internal void ThrowQueuedSaveFailure()
    {
        if (this.saveFailures.TryDequeue(out var failure))
        {
            throw failure;
        }
    }

    /// <summary>
    ///     Finds one committed deduplication marker.
    /// </summary>
    /// <param name="id">The marker document identity.</param>
    /// <returns>The committed marker copy, or <see langword="null" /> when absent.</returns>
    internal MartenProcessedProjectionEvent? FindMarker(string id)
    {
        return this.markers.TryGetValue(id, out var marker) ? CloneMarker(marker) : null;
    }

    /// <summary>
    ///     Finds one committed read-model row and its optimistic concurrency version.
    /// </summary>
    /// <param name="id">The row document identity.</param>
    /// <returns>The committed row copy and version, or <see langword="null" /> when absent.</returns>
    internal StoredRow? FindRow(string id)
    {
        return this.rows.TryGetValue(id, out var stored)
            ? new StoredRow(CloneRow(stored.Document), stored.Version)
            : null;
    }

    /// <summary>
    ///     Inserts one committed read-model row, failing when the identity already exists.
    /// </summary>
    /// <param name="document">The row document to commit.</param>
    internal void InsertRow(MartenProjectionDocument document)
    {
        if (this.rows.ContainsKey(document.Id))
        {
            throw new ConcurrentUpdateException(
                new InvalidOperationException($"Fake Marten database already holds row '{document.Id}'."));
        }

        this.rows[document.Id] = new StoredRow(CloneRow(document), document.Version);
    }

    /// <summary>
    ///     Inserts one committed deduplication marker, failing when the identity already exists.
    /// </summary>
    /// <param name="marker">The marker document to commit.</param>
    internal void InsertMarker(MartenProcessedProjectionEvent marker)
    {
        if (this.markers.ContainsKey(marker.Id))
        {
            throw new ConcurrentUpdateException(
                new InvalidOperationException($"Fake Marten database already holds marker '{marker.Id}'."));
        }

        this.markers[marker.Id] = CloneMarker(marker);
    }

    /// <summary>
    ///     Updates one committed read-model row when its version still matches the loaded version.
    /// </summary>
    /// <param name="document">The row document to commit.</param>
    /// <param name="loadedVersion">The version observed when the row was loaded.</param>
    internal void UpdateRow(MartenProjectionDocument document, int loadedVersion)
    {
        if (!this.rows.TryGetValue(document.Id, out var stored))
        {
            throw new ConcurrentUpdateException(
                new InvalidOperationException($"Fake Marten database no longer holds row '{document.Id}'."));
        }

        if (stored.Version != loadedVersion)
        {
            throw new ConcurrentUpdateException(
                new InvalidOperationException($"Fake Marten database holds row '{document.Id}' at version {stored.Version}, not loaded version {loadedVersion}."));
        }

        this.rows[document.Id] = new StoredRow(CloneRow(document), stored.Version + 1);
    }

    /// <summary>
    ///     Deletes one committed read-model row and one committed marker when present.
    /// </summary>
    /// <param name="id">The document identity to delete.</param>
    internal void DeleteDocument(string id)
    {
        this.rows.Remove(id);
        this.markers.Remove(id);
    }

    private static MartenProcessedProjectionEvent CloneMarker(MartenProcessedProjectionEvent marker)
    {
        return JsonSerializer.Deserialize<MartenProcessedProjectionEvent>(
            JsonSerializer.Serialize(marker, Cloner),
            Cloner)!;
    }

    private static MartenProjectionDocument CloneRow(MartenProjectionDocument document)
    {
        return JsonSerializer.Deserialize<MartenProjectionDocument>(
            JsonSerializer.Serialize(document, Cloner),
            Cloner)!;
    }

    /// <summary>
    ///     One committed read-model row with its optimistic concurrency version.
    /// </summary>
    /// <param name="Document">The committed row document copy.</param>
    /// <param name="Version">The committed optimistic concurrency version.</param>
    internal sealed record StoredRow(MartenProjectionDocument Document, int Version);
}
