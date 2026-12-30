using System;
using LiteBus.Auditing.Abstractions;

namespace LiteBus.Auditing.Storage.Marten;

/// <summary>
///     Assigns stored audit documents to segments with a delegate and opens segments without a genesis document.
/// </summary>
/// <typeparam name="TDocument">The stored audit document type.</typeparam>
/// <remarks>
///     An application that segments by a delegate registers the delegate in the container, so the container can
///     build this segmenter where the chain configuration names a segmenter type. A chain that opens a segment
///     with a genesis document implements <see cref="IAuditSegmenter{TDocument}" /> instead.
/// </remarks>
public sealed class MartenAuditFuncSegmenter<TDocument> : IAuditSegmenter<TDocument>
    where TDocument : class, IAuditChainDocument
{
    private readonly Func<TDocument, string> _segmentOf;

    /// <summary>
    ///     Creates a segmenter that assigns documents to segments with a delegate.
    /// </summary>
    /// <param name="segmentOf">Delegate that returns the segment name for a document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="segmentOf" /> is <see langword="null" />.</exception>
    public MartenAuditFuncSegmenter(Func<TDocument, string> segmentOf)
    {
        ArgumentNullException.ThrowIfNull(segmentOf);
        _segmentOf = segmentOf;
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException"><paramref name="document" /> is <see langword="null" />.</exception>
    public string SegmentOf(TDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        return _segmentOf(document);
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentException"><paramref name="segment" /> is <see langword="null" />, empty, or whitespace.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="first" /> is <see langword="null" />.</exception>
    public TDocument? CreateGenesis(string segment, TDocument first)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(segment);
        ArgumentNullException.ThrowIfNull(first);

        return null;
    }
}
