using LiteBus.Projections.Storage.Marten;

namespace LiteBus.Enterprise.UnitTests.Projections;

/// <summary>
///     In-memory stand-in for the Marten database behind the projection runner tests.
/// </summary>
public sealed class FakeProjectionsMartenDatabase
{
    /// <summary>
    ///     The committed read-model row documents by identity.
    /// </summary>
    private readonly Dictionary<string, MartenProjectionDocument> rows = new(StringComparer.Ordinal);

    /// <summary>
    ///     The committed deduplication markers by identity.
    /// </summary>
    private readonly Dictionary<string, MartenProcessedProjectionEvent> markers = new(StringComparer.Ordinal);

    /// <summary>
    ///     Gets the committed read-model row documents.
    /// </summary>
    public IReadOnlyList<MartenProjectionDocument> Rows
    {
        get { return this.rows.Values.Select(CloneRow).ToArray(); }
    }

    /// <summary>
    ///     Gets the committed deduplication markers.
    /// </summary>
    public IReadOnlyList<MartenProcessedProjectionEvent> Markers
    {
        get { return this.markers.Values.Select(CloneMarker).ToArray(); }
    }

    /// <summary>
    ///     Finds one committed deduplication marker by identity.
    /// </summary>
    /// <param name="id">The marker document identity.</param>
    /// <returns>The committed marker copy, or <see langword="null" /> when absent.</returns>
    internal MartenProcessedProjectionEvent? FindMarker(string id)
    {
        return this.markers.TryGetValue(id, out var marker) ? CloneMarker(marker) : null;
    }

    /// <summary>
    ///     Finds one committed read-model row by identity.
    /// </summary>
    /// <param name="id">The row document identity.</param>
    /// <returns>The committed row copy, or <see langword="null" /> when absent.</returns>
    internal MartenProjectionDocument? FindRow(string id)
    {
        return this.rows.TryGetValue(id, out var row) ? CloneRow(row) : null;
    }

    /// <summary>
    ///     Commits one read-model row document.
    /// </summary>
    /// <param name="document">The row document to commit.</param>
    internal void InsertRow(MartenProjectionDocument document)
    {
        this.rows[document.Id] = CloneRow(document);
    }

    /// <summary>
    ///     Commits one deduplication marker document.
    /// </summary>
    /// <param name="document">The marker document to commit.</param>
    internal void InsertMarker(MartenProcessedProjectionEvent document)
    {
        this.markers[document.Id] = CloneMarker(document);
    }

    /// <summary>
    ///     Commits one read-model row document over the stored row with the same identity.
    /// </summary>
    /// <param name="document">The row document to commit.</param>
    internal void UpdateRow(MartenProjectionDocument document)
    {
        this.rows[document.Id] = CloneRow(document);
    }

    /// <summary>
    ///     Deletes one committed read-model row document.
    /// </summary>
    /// <param name="id">The row document identity.</param>
    internal void DeleteDocument(string id)
    {
        _ = this.rows.Remove(id);
        _ = this.markers.Remove(id);
    }

    /// <summary>
    ///     Copies one read-model row document.
    /// </summary>
    /// <param name="row">The row document to copy.</param>
    /// <returns>The copy.</returns>
    private static MartenProjectionDocument CloneRow(MartenProjectionDocument row)
    {
        return new MartenProjectionDocument
        {
            Id = row.Id,
            ReadModelType = row.ReadModelType,
            KeyText = row.KeyText,
            DataJson = row.DataJson,
            SourceVersion = row.SourceVersion,
            Version = row.Version,
            CreatedAt = row.CreatedAt,
            UpdatedAt = row.UpdatedAt,
        };
    }

    /// <summary>
    ///     Copies one deduplication marker document.
    /// </summary>
    /// <param name="marker">The marker document to copy.</param>
    /// <returns>The copy.</returns>
    private static MartenProcessedProjectionEvent CloneMarker(MartenProcessedProjectionEvent marker)
    {
        return new MartenProcessedProjectionEvent
        {
            Id = marker.Id,
            ProjectionName = marker.ProjectionName,
            EventId = marker.EventId,
            ProcessedAt = marker.ProcessedAt,
        };
    }
}
