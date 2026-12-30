using System;
using LiteBus.Auditing.Abstractions;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Auditing.Linking;
using LiteBus.Auditing.Recording;
using LiteBus.Storage.PostgreSql;
using Npgsql;

namespace LiteBus.Auditing.Storage.PostgreSql;

/// <summary>
///     Writes audit records as PostgreSQL rows, staged in the business transaction for successes and out of band
///     otherwise.
/// </summary>
/// <typeparam name="TDocument">The stored audit document type.</typeparam>
/// <remarks>
///     <para>
///         A record for a successful mediation is staged in the transaction the scope's <see cref="IPostgreSqlTransactionProvider" />
///         reports when one is active, so the record commits or rolls back with the handler change. The chain linker assigns the staged record
///         its position after commit, in commit order.
///     </para>
///     <para>
///         A record for a denial, failure, cancellation, or invalid message cannot ride that transaction, because
///         the unit of work rolls it back on exactly those paths. Those records are staged out of band on their own
///         connection and committed immediately, so a refusal or a fault is still recorded when the change it
///         describes never commits, and the linker still positions them.
///     </para>
///     <para>
///         Registered through <c>AuditingModuleBuilder.UsePostgreSqlStore</c>, which records this trail as the open
///         generic the auditing module closes over the configured document type. The application registers an
///         <see cref="IPostgreSqlTransactionProvider" /> when its business data lives on the same
///         PostgreSQL transaction; without one, every record commits on its own connection.
///     </para>
/// </remarks>
public sealed class PostgreSqlAuditTrail<TDocument> : IAuditTrail
    where TDocument : class, IAuditChainDocument
{
    private readonly PostgreSqlAuditChainStore<TDocument> _store;

    private readonly IAuditRecordMapper<TDocument> _mapper;

    private readonly IAuditSegmenter<TDocument> _segmenter;

    private readonly AuditStagedSegments? _stagedSegments;

    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    ///     Creates an audit trail that writes records as PostgreSQL rows.
    /// </summary>
    /// <param name="store">Chain store that stages documents.</param>
    /// <param name="mapper">Mapper from an audit record to a new stored document.</param>
    /// <param name="segmenter">Segmenter that assigns a stored document to its segment.</param>
    /// <param name="serviceProvider">
    ///     Dispatch-scope provider the staged-segment holder and the business transaction provider are resolved
    ///     from, or <see langword="null" /> when the composition links nothing after commit and stages outside any
    ///     business transaction.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="store" />, <paramref name="mapper" />, or <paramref name="segmenter" /> is
    ///     <see langword="null" />.
    /// </exception>
    public PostgreSqlAuditTrail(
        PostgreSqlAuditChainStore<TDocument> store,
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
    /// <exception cref="ArgumentNullException"><paramref name="record" /> is <see langword="null" />.</exception>
    /// <exception cref="InvalidOperationException">The segmenter returned no segment for the record.</exception>
    /// <remarks>
    ///     The mapper runs through <see cref="IAuditRecordMapper{TDocument}.MapAsync" /> on the connection and
    ///     transaction the record is staged on, offered as <see cref="NpgsqlConnection" /> and
    ///     <see cref="NpgsqlTransaction" /> features, so a row the mapper writes commits or rolls back with the record.
    /// </remarks>
    public async Task WriteAsync(AuditRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        var mapping = AuditMappingScope.Resolve(record, _serviceProvider);
        var succeeded = record.Outcome == AuditOutcome.Succeeded;

        // A success joins the business transaction the scope's transaction provider reports, so it commits or rolls
        // back with the handler change. Any other outcome is rolled back by the unit of work, so it is written on its own
        // connection and transaction and committed immediately.
        var ambient = succeeded
            ? _serviceProvider?.GetService(typeof(IPostgreSqlTransactionProvider)) as IPostgreSqlTransactionProvider
            : null;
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
