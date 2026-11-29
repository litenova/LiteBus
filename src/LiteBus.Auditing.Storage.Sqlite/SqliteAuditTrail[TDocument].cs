using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Linking;
using LiteBus.Auditing.Recording;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Writes audit records as SQLite rows, staged in the business transaction for successes and on an independent
///     connection otherwise.
/// </summary>
/// <typeparam name="TDocument">The stored audit document type.</typeparam>
/// <remarks>
///     <para>
///         A record for a successful mediation is staged in the transaction the scope's
///         <see cref="ISqliteTransactionProvider" /> reports when one is active, so the record commits or rolls back
///         with the handler change. The chain linker assigns the staged record its position after commit, in commit
///         order.
///     </para>
///     <para>
///         A record for a denial, failure, cancellation, or invalid message cannot ride that transaction, because the
///         unit of work rolls it back on those paths. When an active <see cref="ISqliteTransactionProvider" /> is also
///         an <see cref="IUnitOfWorkBoundary" />, it is rolled back before the out-of-band write opens an independent
///         SQLite connection, preventing SQLite single-writer lock contention while preserving the audit record
///         across rollback.
///     </para>
///     <para>
///         Registered through <c>AuditingModuleBuilder.UseSqliteStore</c>, which records this trail as the open
///         generic the auditing module closes over the configured document type. The application registers an
///         <see cref="ISqliteTransactionProvider" /> (such as <see cref="SqliteUnitOfWork" />) when its business data
///         lives on the same SQLite transaction; without one, every record commits on its own connection.
///     </para>
/// </remarks>
public sealed class SqliteAuditTrail<TDocument> : IAuditTrail
    where TDocument : class, IAuditChainDocument
{
    /// <summary>
    ///     The chain store that stages documents in the business transaction or out of band.
    /// </summary>
    private readonly SqliteAuditChainStore<TDocument> _store;

    /// <summary>
    ///     The mapper from an audit record to a new stored document.
    /// </summary>
    private readonly IAuditRecordMapper<TDocument> _mapper;

    /// <summary>
    ///     The segmenter that assigns a stored document to its segment.
    /// </summary>
    private readonly IAuditSegmenter<TDocument> _segmenter;

    /// <summary>
    ///     The holder collecting staged segments for linking after commit, or <see langword="null" /> when the
    ///     composition registered none.
    /// </summary>
    private readonly AuditStagedSegments? _stagedSegments;

    /// <summary>
    ///     The dispatch-scope provider the record mapper and transaction provider are resolved from, or
    ///     <see langword="null" />.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteAuditTrail{TDocument}" /> class.
    /// </summary>
    /// <param name="store">The chain store that stages documents.</param>
    /// <param name="mapper">The mapper from an audit record to a new stored document.</param>
    /// <param name="segmenter">The segmenter that assigns a stored document to its segment.</param>
    /// <param name="serviceProvider">
    ///     The dispatch-scope provider the staged-segment holder and the business transaction provider are resolved
    ///     from, or <see langword="null" /> when the composition links nothing after commit and stages outside any
    ///     business transaction.
    /// </param>
    public SqliteAuditTrail(
        SqliteAuditChainStore<TDocument> store,
        IAuditRecordMapper<TDocument> mapper,
        IAuditSegmenter<TDocument> segmenter,
        IServiceProvider? serviceProvider = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(mapper);
        ArgumentNullException.ThrowIfNull(segmenter);

        _store = store;
        _mapper = mapper;
        _segmenter = segmenter;
        _serviceProvider = serviceProvider;
        _stagedSegments = serviceProvider?.GetService(typeof(AuditStagedSegments)) as AuditStagedSegments;
    }

    /// <inheritdoc />
    /// <remarks>
    ///     The mapper runs through <see cref="IAuditRecordMapper{TDocument}.MapAsync" /> on the connection and
    ///     transaction the record is staged on, offered as <see cref="SqliteConnection" /> and
    ///     <see cref="SqliteTransaction" /> features, so a row the mapper writes commits or rolls back with the record.
    /// </remarks>
    public async Task WriteAsync(AuditRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        var mapping = AuditMappingScope.Resolve(record, _serviceProvider);
        var succeeded = record.Outcome == AuditOutcome.Succeeded;
        var provider = _serviceProvider?.GetService(typeof(ISqliteTransactionProvider)) as ISqliteTransactionProvider;

        // Terminal non-success outcomes cannot ride the ambient business transaction. If an ambient unit-of-work
        // boundary still holds a SQLite writer lock/lease, roll it back before opening an independent connection so
        // the out-of-band audit write never deadlocks or blocks on SQLITE_BUSY and always survives the rollback.
        if (!succeeded &&
            record.Outcome is not AuditOutcome.Intent &&
            provider is IUnitOfWorkBoundary boundary &&
            provider.TryGetCurrent(out _, out _))
        {
            await boundary.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }

        var ambient = succeeded ? provider : null;
        var (_, segment) = await _store.MapAndStageAsync(
            ambient,
            (connection, transaction) =>
            {
                mapping.Features.Set(connection);

                if (transaction is not null)
                {
                    mapping.Features.Set(transaction);
                }

                return _mapper.MapAsync(record, mapping, cancellationToken);
            },
            document => SegmentOf(record, document),
            cancellationToken).ConfigureAwait(false);

        if (succeeded)
        {
            _stagedSegments?.Add(segment);
        }
    }

    /// <summary>
    ///     Gets the segment of a mapped document.
    /// </summary>
    /// <param name="record">The record the document was mapped from, named in the error.</param>
    /// <param name="document">The mapped document.</param>
    /// <returns>The segment.</returns>
    /// <exception cref="InvalidOperationException">The segmenter returned no segment.</exception>
    private string SegmentOf(AuditRecord record, TDocument document)
    {
        var segment = _segmenter.SegmentOf(document);

        if (string.IsNullOrWhiteSpace(segment))
        {
            throw new InvalidOperationException(
                $"The audit segmenter returned no segment for action '{record.Action}'. " +
                "Return a stable segment name from the configured segmenter.");
        }

        return segment;
    }
}
