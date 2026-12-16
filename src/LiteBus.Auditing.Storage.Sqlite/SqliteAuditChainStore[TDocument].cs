using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Auditing.Abstractions;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Stores hash-chained audit documents in SQLite tables: staged and linked documents ordered by
///     <c>staged_order</c>, segment heads with conditional versions, and checkpoints with publish state.
/// </summary>
/// <typeparam name="TDocument">The stored audit document type.</typeparam>
/// <remarks>
///     <para>
///         The stored document type must carry a readable <c>Id</c> property, matched case-insensitively, so staged
///         documents can be ordered, matched, and erased. The constructor fails when it does not. A <see cref="Guid" />
///         identity is formatted as canonical lowercase <c>"D"</c> text; other identity types are converted with the
///         invariant culture. One row exists per identity: staging the same document twice overwrites the staged row
///         rather than duplicating it, so a redelivered record overwrites rather than duplicates.
///     </para>
///     <para>
///         The store holds no connection, transaction, or scoped service, so the auditing module registers it as a
///         singleton. Staging joins the business unit of work through the scoped
///         <see cref="ISqliteTransactionProvider" /> the caller passes: the audit trail passes its scope's provider,
///         so a staged success commits or rolls back with the handler change. <see cref="StageOutOfBandAsync" />,
///         appends, reads, erasure, expiry, and the checkpoint methods run on connections opened from
///         <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" />, with writes serialized through the factory's <c>BEGIN IMMEDIATE</c>
///         write gate and transient lock retry policy. A caller that needs those operations inside its own transaction
///         binds the store with <see cref="UseExistingConnection" />. When a matching
///         <see cref="SqliteAmbientTransaction.Current" /> scope is active for this store's database, writes enlist in
///         that scope on its connection and reads borrow it, so neither blocks on the SQLite write lock the ambient
///         transaction already holds.
///     </para>
///     <para>
///         Appends serialize under <c>BEGIN IMMEDIATE</c>. The store checks the expected head version explicitly and
///         relies on the unique segment and sequence constraint as the backstop; either way a lost race reports
///         <see cref="AuditHeadConflictException" /> and the caller retries against the winner.
///     </para>
///     <para>
///         Every timestamp the store stamps itself comes from the injected clock and is persisted as UTC ticks; every
///         other timestamp is persisted as UTC ticks as the engine passed it.
///     </para>
/// </remarks>
public sealed class SqliteAuditChainStore<TDocument> : IAuditChainStore<TDocument>, ICheckpointSource
    where TDocument : class, IAuditChainDocument
{
    /// <summary>
    ///     The number of documents one segment page reads before yielding them.
    /// </summary>
    private const int SegmentPageSize = 1000;

    /// <summary>
    ///     SQLite primary error code for constraint violations (<c>SQLITE_CONSTRAINT</c>).
    /// </summary>
    private const int SqliteConstraint = 19;

    /// <summary>
    ///     SQLite extended error code for primary-key constraint violations (<c>SQLITE_CONSTRAINT_PRIMARYKEY</c>).
    /// </summary>
    private const int SqliteConstraintPrimaryKey = 1555;

    /// <summary>
    ///     SQLite extended error code for unique constraint violations (<c>SQLITE_CONSTRAINT_UNIQUE</c>).
    /// </summary>
    private const int SqliteConstraintUnique = 2067;

    /// <summary>
    ///     SQLite extended error code for snapshot isolation conflicts (<c>SQLITE_BUSY_SNAPSHOT</c>).
    /// </summary>
    private const int SqliteBusySnapshot = 517;

    /// <summary>
    ///     The JSON options documents, attributes, and signatures are written and read with.
    /// </summary>
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    ///     The SQLite connection factory used to open connections and serialize writes.
    /// </summary>
    private readonly SqliteConnectionFactory _connectionFactory;

    /// <summary>
    ///     The quoted records table name built from store options at construction time.
    /// </summary>
    private readonly string _recordsTable;

    /// <summary>
    ///     The quoted heads table name built from store options at construction time.
    /// </summary>
    private readonly string _headsTable;

    /// <summary>
    ///     The quoted checkpoints table name built from store options at construction time.
    /// </summary>
    private readonly string _checkpointsTable;

    /// <summary>
    ///     The existing open SQLite connection used when callers provide an external transaction boundary.
    /// </summary>
    private readonly SqliteConnection? _transactionConnection;

    /// <summary>
    ///     The existing SQLite transaction used for command execution when provided by the caller.
    /// </summary>
    private readonly SqliteTransaction? _transaction;

    /// <summary>
    ///     The clock that stamps staged documents.
    /// </summary>
    private readonly TimeProvider _clock;

    /// <summary>
    ///     The readable identity property of the stored document type.
    /// </summary>
    private readonly PropertyInfo _identityProperty;

    /// <summary>
    ///     The readable tenant property of the stored document type, or <see langword="null" /> when the type
    ///     carries none.
    /// </summary>
    private readonly PropertyInfo? _tenantProperty;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteAuditChainStore{TDocument}" /> class.
    /// </summary>
    /// <param name="registration">The registered SQLite audit store configuration.</param>
    /// <param name="clock">
    ///     The clock that stamps staged documents, or <see langword="null" /> for <see cref="TimeProvider.System" />.
    /// </param>
    /// <exception cref="InvalidOperationException"><typeparamref name="TDocument" /> carries no readable <c>Id</c> property.</exception>
    /// <remarks>
    ///     The store reads the connection factory and the table names from <paramref name="registration" /> rather than
    ///     taking a bare <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" />, so the auditing module can register the closed store
    ///     by type and the container still resolves the connection factory this audit module registered, even when
    ///     other SQLite modules in the same composition own theirs.
    /// </remarks>
    public SqliteAuditChainStore(
        SqliteAuditStoreRegistration registration,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(registration);

        var options = registration.Options;
        options.Validate();

        _connectionFactory = registration.ConnectionFactory;
        _recordsTable = SqliteIdentifier.Quote(options.TableName);
        _headsTable = SqliteIdentifier.Quote(options.HeadsTableName);
        _checkpointsTable = SqliteIdentifier.Quote(options.CheckpointsTableName);
        _clock = clock ?? TimeProvider.System;
        _identityProperty = ResolveIdentityProperty();
        _tenantProperty = ResolveTenantProperty();
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteAuditChainStore{TDocument}" /> class bound to an
    ///     existing transaction.
    /// </summary>
    /// <param name="source">The store the bound copy inherits its configuration from.</param>
    /// <param name="transactionConnection">The existing open SQLite connection.</param>
    /// <param name="transaction">The existing SQLite transaction.</param>
    private SqliteAuditChainStore(
        SqliteAuditChainStore<TDocument> source,
        SqliteConnection transactionConnection,
        SqliteTransaction transaction)
    {
        _connectionFactory = source._connectionFactory;
        _recordsTable = source._recordsTable;
        _headsTable = source._headsTable;
        _checkpointsTable = source._checkpointsTable;
        _transactionConnection = transactionConnection;
        _transaction = transaction;
        _clock = source._clock;
        _identityProperty = source._identityProperty;
        _tenantProperty = source._tenantProperty;
    }

    /// <summary>
    ///     Returns a store that executes commands on an existing SQLite connection and transaction.
    /// </summary>
    /// <param name="connection">The existing open connection owned by the caller.</param>
    /// <param name="transaction">The transaction that should contain audit writes.</param>
    /// <returns>A store instance bound to the supplied connection and transaction.</returns>
    public SqliteAuditChainStore<TDocument> UseExistingConnection(
        SqliteConnection connection,
        SqliteTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        if (!ReferenceEquals(transaction.Connection, connection))
        {
            throw new ArgumentException("The supplied transaction must belong to the supplied connection.", nameof(transaction));
        }

        if (connection.State != ConnectionState.Open)
        {
            throw new InvalidOperationException("The supplied connection must already be open.");
        }

        return new SqliteAuditChainStore<TDocument>(this, connection, transaction);
    }

    /// <inheritdoc />
    public async ValueTask<AuditSegmentHead?> ReadHeadAsync(string segment, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(segment);

        var scope = await OpenReadScopeAsync(cancellationToken).ConfigureAwait(false);
        await using (scope.ConfigureAwait(false))
        {
            return await ReadHeadInScopeAsync(scope.Connection, scope.Transaction, segment, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    ///     The appended documents must belong to <paramref name="segment" /> and carry strictly increasing
    ///     sequences; an empty list moves the head only, which is how the checkpoint lifecycle records a cut. A
    ///     document that matches a staged row by identity is linked in place, so the after-commit linker never
    ///     duplicates it; a document with no staged row is inserted. A document whose identity is already linked,
    ///     or whose staged row belongs to another segment, is rejected, because repositioning a committed record
    ///     would rewrite the chain suffix. A stored head that expired rejects the append, because an expired
    ///     segment accepts no further records. The first append stores the described identity from
    ///     <paramref name="updated" />; later appends keep the stored identity and move the position only.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    ///     The segment expired, a document belongs to another segment, a document is already linked, or
    ///     <paramref name="updated" /> targets another segment.
    /// </exception>
    public async ValueTask AppendAsync(
        string segment,
        AuditSegmentHead expected,
        IReadOnlyList<TDocument> documents,
        AuditSegmentHead updated,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(segment);
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(updated);

        if (!string.Equals(segment, updated.Info.Key, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The updated audit head targets segment '{updated.Info.Key}' but the append targets '{segment}'.");
        }

        ThrowIfUnexpectedDocuments(segment, documents);

        await ExecuteWriteAsync(
            null,
            async (connection, transaction, ct) =>
            {
                try
                {
                    var stored = await ReadHeadInScopeAsync(connection, transaction, segment, ct)
                        .ConfigureAwait(false);

                    if (stored is null)
                    {
                        if (expected.Version != 0)
                        {
                            throw new AuditHeadConflictException(
                                $"The audit segment '{segment}' has no stored head but the append expected version {expected.Version}.");
                        }

                        await InsertHeadAsync(connection, transaction, updated, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        if (stored.Expired)
                        {
                            throw new InvalidOperationException(
                                $"The audit segment '{segment}' has expired and no longer accepts records.");
                        }

                        if (stored.Version != expected.Version)
                        {
                            throw new AuditHeadConflictException(
                                $"The audit segment '{segment}' changed between read and write: expected head version {expected.Version} but found {stored.Version}.");
                        }

                        await UpdateHeadAsync(connection, transaction, updated, ct).ConfigureAwait(false);
                    }

                    await PersistLinkedDocumentsAsync(connection, transaction, segment, documents, ct)
                        .ConfigureAwait(false);
                }
                catch (SqliteException exception) when (IsHeadWriteConflict(exception))
                {
                    throw new AuditHeadConflictException(
                        $"The audit segment '{segment}' changed between read and write: another writer committed first.",
                        exception);
                }
            },
            joinAmbientTransaction: true,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Stages an unlinked document, joining the business transaction <paramref name="transactionProvider" />
    ///     reports when it has one.
    /// </summary>
    /// <param name="segment">The segment the document belongs to. The store assigns the document to it.</param>
    /// <param name="document">The document without a chain position.</param>
    /// <param name="transactionProvider">
    ///     The scoped provider of the business transaction, or <see langword="null" /> to stage on the store's own
    ///     connection.
    /// </param>
    /// <param name="cancellationToken">The token used to cancel the staging.</param>
    /// <returns>A task representing the asynchronous staging.</returns>
    /// <remarks>
    ///     The store is a singleton and holds no transaction, so the caller passes the provider of its own scope.
    ///     Staging the same document twice overwrites the staged row rather than duplicating it, so a redelivered
    ///     record overwrites rather than duplicates. Staging a document whose identity is already linked leaves the
    ///     linked row untouched: the record was delivered before and its chain position stands. Staging creates no
    ///     head: the first append creates the head from the described identity, and the after-commit linker links
    ///     staged records for their known segment right after commit.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The document already carries a chain position.</exception>
    public ValueTask StageAsync(
        string segment,
        TDocument document,
        ISqliteTransactionProvider? transactionProvider,
        CancellationToken cancellationToken)
    {
        return StageCoreAsync(segment, document, transactionProvider, joinAmbientTransaction: true, cancellationToken);
    }

    /// <summary>
    ///     Stages an unlinked document on its own connection and commits it immediately, outside the business
    ///     transaction.
    /// </summary>
    /// <param name="segment">The segment the document belongs to. The store assigns the document to it.</param>
    /// <param name="document">The document without a chain position.</param>
    /// <param name="cancellationToken">The token used to cancel the staging.</param>
    /// <returns>A task representing the asynchronous staging.</returns>
    /// <remarks>
    ///     The unit of work rolls the business transaction back on a denial, failure, cancellation, or invalid
    ///     message, so staging such a record on that transaction would lose it. This method never joins the ambient
    ///     transaction, so the record survives the rollback it describes and the linker still positions it in commit
    ///     order.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The document already carries a chain position.</exception>
    public ValueTask StageOutOfBandAsync(string segment, TDocument document, CancellationToken cancellationToken)
    {
        return StageCoreAsync(segment, document, null, joinAmbientTransaction: false, cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Documents stream in the order they staged, oldest first, by <c>staged_order</c> (<c>INTEGER PRIMARY KEY
    ///     AUTOINCREMENT</c>) rather than the staged timestamp, so two records staged inside one clock tick still
    ///     link in commit order and survive <c>VACUUM</c>. A document staged twice is returned once, because staging
    ///     overwrites the staged row rather than duplicating it.
    /// </remarks>
    public async IAsyncEnumerable<TDocument> ListUnlinkedAsync(
        string segment,
        TimeSpan? olderThan,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(segment);

        if (olderThan.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(olderThan.Value, TimeSpan.Zero);
        }

        var scope = await OpenReadScopeAsync(cancellationToken).ConfigureAwait(false);
        await using (scope.ConfigureAwait(false))
        {
            using var command = scope.CreateCommand(
                $"""
                 SELECT document_key, document
                 FROM {_recordsTable}
                 WHERE segment = @segment
                   AND sequence = 0
                   AND (@cutoff IS NULL OR staged_at <= @cutoff)
                 ORDER BY staged_order ASC;
                 """);
            command.Parameters.AddWithValue("@segment", segment);
            AddNullableParameter(
                command,
                "@cutoff",
                olderThan.HasValue ? SqliteValueEncoding.ToUtcTicks(_clock.GetUtcNow() - olderThan.Value) : null);

            var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    yield return DeserializeDocument(reader.GetString(1), reader.GetString(0), segment);
                }
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Segments stream ordered by segment key.
    /// </remarks>
    public async IAsyncEnumerable<string> ListUnlinkedSegmentsAsync(
        TimeSpan? olderThan,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (olderThan.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(olderThan.Value, TimeSpan.Zero);
        }

        var scope = await OpenReadScopeAsync(cancellationToken).ConfigureAwait(false);
        await using (scope.ConfigureAwait(false))
        {
            using var command = scope.CreateCommand(
                $"""
                 SELECT DISTINCT segment
                 FROM {_recordsTable}
                 WHERE sequence = 0
                   AND (@cutoff IS NULL OR staged_at <= @cutoff)
                 ORDER BY segment ASC;
                 """);
            AddNullableParameter(
                command,
                "@cutoff",
                olderThan.HasValue ? SqliteValueEncoding.ToUtcTicks(_clock.GetUtcNow() - olderThan.Value) : null);

            var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    yield return reader.GetString(0);
                }
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Documents stream in keyset pages of <see cref="SegmentPageSize" /> ordered by sequence, so verifying a
    ///     large segment holds one page at a time. The cursor advances past the last sequence returned, which stays
    ///     correct across gaps of any size: each page starts at the first sequence after the last one returned, and
    ///     an empty page ends the enumeration.
    /// </remarks>
    public async IAsyncEnumerable<TDocument> ReadSegmentAsync(
        string segment,
        long fromSequence,
        long? toSequence,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(segment);
        ArgumentOutOfRangeException.ThrowIfNegative(fromSequence);

        if (toSequence.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(toSequence.Value);

            if (toSequence.Value < fromSequence)
            {
                throw new ArgumentException(
                    "The last sequence to read must not precede the first sequence.",
                    nameof(toSequence));
            }
        }

        var scope = await OpenReadScopeAsync(cancellationToken).ConfigureAwait(false);
        await using (scope.ConfigureAwait(false))
        {
            var cursor = Math.Max(fromSequence, 1);

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                using var command = scope.CreateCommand(
                    $"""
                     SELECT document_key, sequence, document
                     FROM {_recordsTable}
                     WHERE segment = @segment
                       AND sequence >= @cursor
                       AND (@toSequence IS NULL OR sequence <= @toSequence)
                     ORDER BY sequence ASC
                     LIMIT {SegmentPageSize};
                     """);
                command.Parameters.AddWithValue("@segment", segment);
                command.Parameters.AddWithValue("@cursor", cursor);
                AddNullableParameter(command, "@toSequence", toSequence);

                List<TDocument> page = [];
                var last = 0L;

                var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        last = reader.GetInt64(1);
                        page.Add(DeserializeDocument(reader.GetString(2), reader.GetString(0), segment));
                    }
                }

                if (page.Count == 0)
                {
                    yield break;
                }

                foreach (var document in page)
                {
                    yield return document;
                }

                if (toSequence.HasValue && last >= toSequence.Value)
                {
                    yield break;
                }

                if (last == long.MaxValue)
                {
                    yield break;
                }

                cursor = last + 1;
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>
    ///     The tenant, opened-before, and expiry predicates run in SQLite, and each named attribute adds one
    ///     <c>json_each(attributes)</c> predicate so keys containing dots or special characters match accurately.
    ///     Heads stream ordered by segment key.
    /// </remarks>
    public async IAsyncEnumerable<AuditSegmentHead> ListHeadsAsync(
        AuditSegmentFilter filter,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var scope = await OpenReadScopeAsync(cancellationToken).ConfigureAwait(false);
        await using (scope.ConfigureAwait(false))
        {
            var sql = new StringBuilder();
            sql.Append(
                CultureInfo.InvariantCulture,
                $"""
                 SELECT segment, tenant_id, attributes, opened_at, last_sequence, last_hash,
                     document_count, last_checkpoint_sequence, last_checkpoint_at, expired, version
                 FROM {_headsTable}
                 WHERE 1 = 1
                 """);

            if (filter.TenantId is not null)
            {
                sql.Append(" AND tenant_id = @tenantId");
            }

            AppendAttributePredicates(sql, filter.Attributes);

            if (filter.OpenedBefore.HasValue)
            {
                sql.Append(" AND opened_at < @openedBefore");
            }

            if (!filter.IncludeExpired)
            {
                sql.Append(" AND expired = 0");
            }

            sql.Append(" ORDER BY segment ASC;");

            using var command = scope.CreateCommand(sql.ToString());
            AddFilterParameters(command, filter);

            var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    yield return MapHead(reader);
                }
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Stored by checkpoint identity, so storing the same checkpoint twice overwrites rather than
    ///     duplicates: the identity stays stable across publish retries and anchors never diverge. The head
    ///     is untouched: the checkpoint lifecycle advances it past the cut with its own conditional append.
    /// </remarks>
    public ValueTask StoreCheckpointAsync(AuditCheckpoint checkpoint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);

        return ExecuteWriteAsync(
            null,
            async (connection, transaction, ct) =>
            {
                using var command = CreateCommand(
                    connection,
                    transaction,
                    $"""
                     INSERT INTO {_checkpointsTable}
                         (id, segment, sequence, document_count, hash, hash_scheme, kind, created_at,
                          signature_scheme, signature_value, label, publish_state, publish_attempts,
                          last_publish_error, signatures)
                     VALUES (@id, @segment, @sequence, @documentCount, @hash, @hashScheme, @kind, @createdAt,
                         @signatureScheme, @signatureValue, @label, @publishState, @publishAttempts,
                         @lastPublishError, @signatures)
                     ON CONFLICT (id) DO UPDATE SET
                         segment = excluded.segment,
                         sequence = excluded.sequence,
                         document_count = excluded.document_count,
                         hash = excluded.hash,
                         hash_scheme = excluded.hash_scheme,
                         kind = excluded.kind,
                         created_at = excluded.created_at,
                         signature_scheme = excluded.signature_scheme,
                         signature_value = excluded.signature_value,
                         label = excluded.label,
                         publish_state = excluded.publish_state,
                         publish_attempts = excluded.publish_attempts,
                         last_publish_error = excluded.last_publish_error,
                         signatures = excluded.signatures;
                     """);
                command.Parameters.AddWithValue("@id", SqliteValueEncoding.FormatGuid(checkpoint.Id));
                command.Parameters.AddWithValue("@segment", checkpoint.Segment);
                command.Parameters.AddWithValue("@sequence", checkpoint.Sequence);
                command.Parameters.AddWithValue("@documentCount", checkpoint.Count);
                command.Parameters.AddWithValue("@hash", checkpoint.Hash);
                command.Parameters.AddWithValue("@hashScheme", checkpoint.HashScheme);
                command.Parameters.AddWithValue("@kind", (int) checkpoint.Kind);
                command.Parameters.AddWithValue("@createdAt", SqliteValueEncoding.ToUtcTicks(checkpoint.CreatedAt));
                AddNullableParameter(command, "@signatureScheme", checkpoint.Signature?.Scheme);
                AddNullableParameter(command, "@signatureValue", checkpoint.Signature?.Value);
                AddNullableParameter(command, "@label", checkpoint.Label);
                command.Parameters.AddWithValue("@publishState", (int) checkpoint.PublishState);
                command.Parameters.AddWithValue("@publishAttempts", checkpoint.PublishAttempts);
                AddNullableParameter(command, "@lastPublishError", checkpoint.LastPublishError);
                command.Parameters.AddWithValue("@signatures", JsonSerializer.Serialize(checkpoint.Signatures, JsonOptions));

                await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            },
            joinAmbientTransaction: true,
            cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask<AuditCheckpoint?> ReadCheckpointAsync(Guid checkpointId, CancellationToken cancellationToken)
    {
        if (checkpointId == Guid.Empty)
        {
            throw new ArgumentException("The checkpoint identifier must not be empty.", nameof(checkpointId));
        }

        var scope = await OpenReadScopeAsync(cancellationToken).ConfigureAwait(false);
        await using (scope.ConfigureAwait(false))
        {
            using var command = scope.CreateCommand(
                $"""
                 SELECT id, segment, sequence, document_count, hash, hash_scheme, kind, created_at,
                     signature_scheme, signature_value, label, publish_state, publish_attempts,
                     last_publish_error, signatures
                 FROM {_checkpointsTable}
                 WHERE id = @id;
                 """);
            command.Parameters.AddWithValue("@id", SqliteValueEncoding.FormatGuid(checkpointId));

            var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    return null;
                }

                return MapCheckpoint(reader);
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Checkpoints stream oldest first, so the publish retrier retries the longest-waiting checkpoint next.
    /// </remarks>
    public async IAsyncEnumerable<AuditCheckpoint> ListUnpublishedAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var scope = await OpenReadScopeAsync(cancellationToken).ConfigureAwait(false);
        await using (scope.ConfigureAwait(false))
        {
            using var command = scope.CreateCommand(
                $"""
                 SELECT id, segment, sequence, document_count, hash, hash_scheme, kind, created_at,
                     signature_scheme, signature_value, label, publish_state, publish_attempts,
                     last_publish_error, signatures
                 FROM {_checkpointsTable}
                 WHERE publish_state = @pending
                 ORDER BY created_at ASC, id ASC;
                 """);
            command.Parameters.AddWithValue("@pending", (int) CheckpointPublishState.Pending);

            var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    yield return MapCheckpoint(reader);
                }
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Marking a checkpoint that no longer exists is a no-op: erasure deletes stored checkpoints, and a
    ///     publish retry that loses that race has nothing left to mark.
    /// </remarks>
    public ValueTask MarkPublishedAsync(
        Guid checkpointId,
        string? publishError,
        CancellationToken cancellationToken)
    {
        if (checkpointId == Guid.Empty)
        {
            throw new ArgumentException("The checkpoint identifier must not be empty.", nameof(checkpointId));
        }

        return ExecuteWriteAsync(
            null,
            async (connection, transaction, ct) =>
            {
                var formattedId = SqliteValueEncoding.FormatGuid(checkpointId);

                if (publishError is null)
                {
                    using var published = CreateCommand(
                        connection,
                        transaction,
                        $"""
                         UPDATE {_checkpointsTable}
                         SET publish_state = @published,
                             publish_attempts = publish_attempts + 1,
                             last_publish_error = NULL
                         WHERE id = @id;
                         """);
                    published.Parameters.AddWithValue("@published", (int) CheckpointPublishState.Published);
                    published.Parameters.AddWithValue("@id", formattedId);

                    await published.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    return;
                }

                using var failed = CreateCommand(
                    connection,
                    transaction,
                    $"""
                     UPDATE {_checkpointsTable}
                     SET publish_state = @pending,
                         publish_attempts = publish_attempts + 1,
                         last_publish_error = @publishError
                     WHERE id = @id;
                     """);
                failed.Parameters.AddWithValue("@pending", (int) CheckpointPublishState.Pending);
                failed.Parameters.AddWithValue("@publishError", publishError);
                failed.Parameters.AddWithValue("@id", formattedId);

                await failed.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            },
            joinAmbientTransaction: true,
            cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    ///     <para>
    ///         Erasure ignores whether a segment expired: an expired segment selected by the tenant, attribute, or
    ///         age predicates is erased with the rest, because erasure leaves nothing identifying. An empty filter
    ///         matches every segment.
    ///     </para>
    ///     <para>
    ///         Segments are matched by their heads using <c>json_each</c> for attribute predicates, and deleted via
    ///         <c>json_each</c> over the matched segment list. When the filter carries no attribute predicates, a
    ///         staged document whose segment has no head yet is matched by its own tenant when the filter names one
    ///         and by its <c>staged_at</c> timestamp when the filter names an opened-before cutoff, so an empty
    ///         filter and an opened-before-only filter also erase headless staged rows. A filter that names
    ///         attributes matches no headless staged segment, because attributes are stored on the head row. A
    ///         staged document whose segment has a head is deleted only when that head matches the whole filter,
    ///         attributes and opened-before included, through the matched segment list, leaving the staged rows of
    ///         a headed segment that fails any predicate intact.
    ///     </para>
    /// </remarks>
    public ValueTask EraseAsync(AuditSegmentFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        return ExecuteWriteAsync(
            null,
            async (connection, transaction, ct) =>
            {
                var matched = await ListMatchingSegmentsAsync(connection, transaction, filter, ct)
                    .ConfigureAwait(false);

                if (matched.Count > 0)
                {
                    var segmentsJson = JsonSerializer.Serialize(matched);

                    using (var deleteRecords = CreateCommand(
                        connection,
                        transaction,
                        $"""
                         DELETE FROM {_recordsTable}
                         WHERE segment IN (SELECT value FROM json_each(@segments));
                         """))
                    {
                        deleteRecords.Parameters.AddWithValue("@segments", segmentsJson);
                        await deleteRecords.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    using (var deleteHeads = CreateCommand(
                        connection,
                        transaction,
                        $"""
                         DELETE FROM {_headsTable}
                         WHERE segment IN (SELECT value FROM json_each(@segments));
                         """))
                    {
                        deleteHeads.Parameters.AddWithValue("@segments", segmentsJson);
                        await deleteHeads.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    using (var deleteCheckpoints = CreateCommand(
                        connection,
                        transaction,
                        $"""
                         DELETE FROM {_checkpointsTable}
                         WHERE segment IN (SELECT value FROM json_each(@segments));
                         """))
                    {
                        deleteCheckpoints.Parameters.AddWithValue("@segments", segmentsJson);
                        await deleteCheckpoints.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }
                }

                if (filter.TenantId is not null || filter.Attributes is not { Count: > 0 })
                {
                    var sql = new StringBuilder();
                    sql.Append(
                        CultureInfo.InvariantCulture,
                        $"""
                         DELETE FROM {_recordsTable}
                         WHERE sequence = 0
                           AND NOT EXISTS (
                               SELECT 1
                               FROM {_headsTable}
                               WHERE {_headsTable}.segment = {_recordsTable}.segment)
                         """);

                    if (filter.TenantId is not null)
                    {
                        sql.Append(" AND tenant_id = @tenantId");
                    }

                    if (filter.OpenedBefore.HasValue)
                    {
                        sql.Append(" AND staged_at < @openedBefore");
                    }

                    sql.Append(';');

                    using var deleteStaged = CreateCommand(connection, transaction, sql.ToString());

                    if (filter.TenantId is not null)
                    {
                        deleteStaged.Parameters.AddWithValue("@tenantId", filter.TenantId);
                    }

                    if (filter.OpenedBefore.HasValue)
                    {
                        deleteStaged.Parameters.AddWithValue(
                            "@openedBefore",
                            SqliteValueEncoding.ToUtcTicks(filter.OpenedBefore.Value));
                    }

                    await deleteStaged.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            },
            joinAmbientTransaction: true,
            cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Retention, not erasure: the staged and linked rows go, while the head stays marked expired and
    ///     the stored checkpoints stay for verification. Writes run under <c>BEGIN IMMEDIATE</c>, so a concurrent
    ///     append waits for the expiry and is then rejected against the expired head.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The segment has no head, holds no records, or has already expired.</exception>
    public ValueTask ExpireAsync(string segment, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(segment);

        return ExecuteWriteAsync(
            null,
            async (connection, transaction, ct) =>
            {
                var stored = await ReadHeadInScopeAsync(connection, transaction, segment, ct)
                    .ConfigureAwait(false);

                if (stored is null || stored.LastSequence == 0)
                {
                    throw new InvalidOperationException(
                        $"The audit segment '{segment}' holds no records, so it cannot expire.");
                }

                if (stored.Expired)
                {
                    throw new InvalidOperationException(
                        $"The audit segment '{segment}' has expired already, so it cannot expire again.");
                }

                using (var deleteRecords = CreateCommand(
                    connection,
                    transaction,
                    $"""
                     DELETE FROM {_recordsTable}
                     WHERE segment = @segment;
                     """))
                {
                    deleteRecords.Parameters.AddWithValue("@segment", segment);
                    await deleteRecords.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                using (var expireHead = CreateCommand(
                    connection,
                    transaction,
                    $"""
                     UPDATE {_headsTable}
                     SET expired = 1,
                         version = version + 1
                     WHERE segment = @segment;
                     """))
                {
                    expireHead.Parameters.AddWithValue("@segment", segment);
                    await expireHead.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            },
            joinAmbientTransaction: true,
            cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask<AuditCheckpoint?> GetLatestAsync(string segment, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(segment);

        var scope = await OpenReadScopeAsync(cancellationToken).ConfigureAwait(false);
        await using (scope.ConfigureAwait(false))
        {
            using var command = scope.CreateCommand(
                $"""
                 SELECT id, segment, sequence, document_count, hash, hash_scheme, kind, created_at,
                     signature_scheme, signature_value, label, publish_state, publish_attempts,
                     last_publish_error, signatures
                 FROM {_checkpointsTable}
                 WHERE segment = @segment
                 ORDER BY sequence DESC, created_at DESC, id DESC
                 LIMIT 1;
                 """);
            command.Parameters.AddWithValue("@segment", segment);

            var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    return null;
                }

                return MapCheckpoint(reader);
            }
        }
    }

    /// <summary>
    ///     Maps a record in the scope its staged row is written in and stages the mapped document there, so anything
    ///     the mapper writes through the connection commits or rolls back with the record.
    /// </summary>
    /// <param name="ambient">
    ///     The provider of the business transaction to join, which is the success path, or <see langword="null" />
    ///     for the out-of-band path, which enlists in a matching ambient SQLite transaction when one is active and
    ///     otherwise opens its own connection and transaction and commits them before returning.
    /// </param>
    /// <param name="map">Maps the record with the scope's connection and transaction.</param>
    /// <param name="segmentOf">Returns the segment of the mapped document.</param>
    /// <param name="cancellationToken">The token used to cancel the mapping and the staging.</param>
    /// <returns>The staged document and its segment.</returns>
    internal ValueTask<(TDocument Document, string Segment)> MapAndStageAsync(
        ISqliteTransactionProvider? ambient,
        Func<SqliteConnection, SqliteTransaction?, ValueTask<TDocument>> map,
        Func<TDocument, string> segmentOf,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(segmentOf);

        return ExecuteWriteAsync(
            ambient,
            async (connection, transaction, ct) =>
            {
                var document = await map(connection, transaction).ConfigureAwait(false);
                var segment = segmentOf(document);

                await StageInScopeAsync(connection, transaction, segment, document, ct).ConfigureAwait(false);

                return (document, segment);
            },
            joinAmbientTransaction: true,
            cancellationToken);
    }

    /// <summary>
    ///     Determines whether an ambient transaction scope targets the SQLite database this store writes to.
    /// </summary>
    /// <param name="scope">The ambient scope to test.</param>
    /// <returns>
    ///     <see langword="true" /> when <paramref name="scope" /> matches this store's database key; otherwise,
    ///     <see langword="false" />.
    /// </returns>
    internal bool MatchesAmbientDatabase(SqliteAmbientTransactionScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);

        return scope.MatchesDatabase(_connectionFactory.DatabaseKey);
    }

    /// <summary>
    ///     Gets the active ambient SQLite transaction scope when it targets this store's database, or
    ///     <see langword="null" /> when no matching scope is active.
    /// </summary>
    private SqliteAmbientTransactionScope? MatchingAmbientScope =>
        SqliteAmbientTransaction.Current is { } ambient && MatchesAmbientDatabase(ambient) ? ambient : null;

    /// <summary>
    ///     Opens a read scope on the bound connection, the matching ambient transaction connection, or a leased
    ///     connection from the factory.
    /// </summary>
    /// <param name="cancellationToken">The token used to cancel opening the connection.</param>
    /// <returns>The read scope that owns disposing any leased connection.</returns>
    /// <remarks>
    ///     A borrowed ambient connection reads the transaction's own uncommitted rows and never contends for the
    ///     SQLite write lock the ambient transaction holds. The scope borrows without disposing: the ambient owner
    ///     disposes the connection when its transaction completes.
    /// </remarks>
    private async ValueTask<AuditReadScope> OpenReadScopeAsync(CancellationToken cancellationToken)
    {
        if (_transactionConnection is not null && _transaction is not null)
        {
            return AuditReadScope.FromBorrowed(_transactionConnection, _transaction);
        }

        if (MatchingAmbientScope is { } ambientScope)
        {
            return AuditReadScope.FromBorrowed(ambientScope.Connection, ambientScope.Transaction);
        }

        var lease = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return AuditReadScope.FromLease(lease);
    }

    /// <summary>
    ///     Executes a write callback on the bound connection, an ambient transaction, a matching ambient SQLite
    ///     transaction scope, or a factory-managed <c>BEGIN IMMEDIATE</c> transaction.
    /// </summary>
    /// <typeparam name="TResult">The result returned by <paramref name="action" />.</typeparam>
    /// <param name="ambient">The optional ambient transaction provider to enlist with.</param>
    /// <param name="action">The write callback.</param>
    /// <param name="joinAmbientTransaction">
    ///     <see langword="true" /> to enlist in the matching ambient SQLite transaction scope when neither a bound
    ///     connection nor <paramref name="ambient" /> supplies a transaction; otherwise, <see langword="false" />.
    /// </param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The result of <paramref name="action" />.</returns>
    /// <remarks>
    ///     Enlisting in the matching ambient scope runs the callback inside that scope's exclusive gate on its
    ///     connection and transaction, so the write commits or rolls back with the ambient transaction instead of
    ///     opening a second writer against the SQLite write lock it holds. Callers that already run inside the
    ///     ambient scope pass a provider for it and never reach the ambient branch, so the gate is not re-entered.
    /// </remarks>
    private async ValueTask<TResult> ExecuteWriteAsync<TResult>(
        ISqliteTransactionProvider? ambient,
        Func<SqliteConnection, SqliteTransaction?, CancellationToken, ValueTask<TResult>> action,
        bool joinAmbientTransaction,
        CancellationToken cancellationToken)
    {
        if (_transactionConnection is not null && _transaction is not null)
        {
            return await action(_transactionConnection, _transaction, cancellationToken).ConfigureAwait(false);
        }

        if (ambient is not null && ambient.TryGetCurrent(out var connection, out var transaction))
        {
            return await action(connection, transaction, cancellationToken).ConfigureAwait(false);
        }

        if (joinAmbientTransaction && MatchingAmbientScope is { } ambientScope)
        {
            return await ambientScope.RunExclusiveAsync(
                async (ambientConnection, ambientTransaction, ambientCancellationToken) =>
                    await action(ambientConnection, ambientTransaction, ambientCancellationToken).ConfigureAwait(false),
                cancellationToken).ConfigureAwait(false);
        }

        return await _connectionFactory.ExecuteWriteAsync(
            async (ownedConnection, ownedTransaction, ct) =>
                await action(ownedConnection, ownedTransaction, ct).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Executes a non-returning write callback on the bound connection, an ambient transaction, a matching
    ///     ambient SQLite transaction scope, or a factory-managed <c>BEGIN IMMEDIATE</c> transaction.
    /// </summary>
    /// <param name="ambient">The optional ambient transaction provider to enlist with.</param>
    /// <param name="action">The write callback.</param>
    /// <param name="joinAmbientTransaction">
    ///     <see langword="true" /> to enlist in the matching ambient SQLite transaction scope when neither a bound
    ///     connection nor <paramref name="ambient" /> supplies a transaction; otherwise, <see langword="false" />.
    /// </param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>A task representing the asynchronous write.</returns>
    private async ValueTask ExecuteWriteAsync(
        ISqliteTransactionProvider? ambient,
        Func<SqliteConnection, SqliteTransaction?, CancellationToken, ValueTask> action,
        bool joinAmbientTransaction,
        CancellationToken cancellationToken)
    {
        await ExecuteWriteAsync<int>(
            ambient,
            async (connection, transaction, ct) =>
            {
                await action(connection, transaction, ct).ConfigureAwait(false);
                return 0;
            },
            joinAmbientTransaction,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Stages an unlinked document, joining the business transaction a provider reports when it has one.
    /// </summary>
    /// <param name="segment">The segment the document belongs to. The store assigns the document to it.</param>
    /// <param name="document">The document without a chain position.</param>
    /// <param name="ambient">
    ///     The provider of the business transaction to join, or <see langword="null" /> when no provider supplies
    ///     one.
    /// </param>
    /// <param name="joinAmbientTransaction">
    ///     <see langword="true" /> to enlist in the matching ambient SQLite transaction scope when
    ///     <paramref name="ambient" /> supplies no transaction; <see langword="false" /> to always stage on the
    ///     store's own connection.
    /// </param>
    /// <param name="cancellationToken">The token used to cancel the staging.</param>
    /// <returns>A task representing the asynchronous staging.</returns>
    /// <exception cref="InvalidOperationException">The document already carries a chain position.</exception>
    private ValueTask StageCoreAsync(
        string segment,
        TDocument document,
        ISqliteTransactionProvider? ambient,
        bool joinAmbientTransaction,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(segment);
        ArgumentNullException.ThrowIfNull(document);

        return ExecuteWriteAsync(
            ambient,
            (connection, transaction, ct) => StageInScopeAsync(connection, transaction, segment, document, ct),
            joinAmbientTransaction,
            cancellationToken);
    }

    /// <summary>
    ///     Stages an unlinked document on an open connection and transaction.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active SQLite transaction, or <see langword="null" />.</param>
    /// <param name="segment">The segment the document belongs to. The store assigns the document to it.</param>
    /// <param name="document">The document without a chain position.</param>
    /// <param name="cancellationToken">The token used to cancel the staging.</param>
    /// <returns>A task representing the asynchronous staging.</returns>
    /// <exception cref="InvalidOperationException">The document already carries a chain position.</exception>
    private async ValueTask StageInScopeAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string segment,
        TDocument document,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(segment);
        ArgumentNullException.ThrowIfNull(document);

        var key = DocumentKey(document);

        if (document.Sequence != 0 ||
            document.PreviousHash is not null ||
            document.Hash is not null ||
            document.HashScheme is not null)
        {
            throw new InvalidOperationException(
                $"The audit document '{key}' already carries a chain position and cannot be staged as unlinked.");
        }

        document.Segment = segment;

        using var command = CreateCommand(
            connection,
            transaction,
            $"""
             INSERT INTO {_recordsTable}
                 (document_key, segment, sequence, previous_hash, hash, hash_scheme, tenant_id, document, staged_at)
             VALUES (@key, @segment, 0, NULL, NULL, NULL, @tenantId, @document, @stagedAt)
             ON CONFLICT (document_key) DO UPDATE SET
                 segment = excluded.segment,
                 tenant_id = excluded.tenant_id,
                 document = excluded.document,
                 staged_at = excluded.staged_at
             WHERE {_recordsTable}.sequence = 0;
             """);
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@segment", segment);
        AddNullableParameter(command, "@tenantId", DocumentTenant(document));
        command.Parameters.AddWithValue("@document", JsonSerializer.Serialize(document, JsonOptions));
        command.Parameters.AddWithValue("@stagedAt", SqliteValueEncoding.ToUtcTicks(_clock.GetUtcNow()));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Reads the head of a segment on an open connection and transaction.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active SQLite transaction, or <see langword="null" />.</param>
    /// <param name="segment">The segment key.</param>
    /// <param name="cancellationToken">The token used to cancel the read.</param>
    /// <returns>The head, or <see langword="null" /> when the segment has no head yet.</returns>
    private async ValueTask<AuditSegmentHead?> ReadHeadInScopeAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string segment,
        CancellationToken cancellationToken)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            $"""
             SELECT segment, tenant_id, attributes, opened_at, last_sequence, last_hash,
                 document_count, last_checkpoint_sequence, last_checkpoint_at, expired, version
             FROM {_headsTable}
             WHERE segment = @segment;
             """);
        command.Parameters.AddWithValue("@segment", segment);

        var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            return MapHead(reader);
        }
    }

    /// <summary>
    ///     Inserts the head a first append creates from the described identity.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active SQLite transaction, or <see langword="null" />.</param>
    /// <param name="updated">The head after the append.</param>
    /// <param name="cancellationToken">The token used to cancel the insert.</param>
    /// <returns>A task representing the asynchronous insert.</returns>
    private async ValueTask InsertHeadAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        AuditSegmentHead updated,
        CancellationToken cancellationToken)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            $"""
             INSERT INTO {_headsTable}
                 (segment, tenant_id, attributes, opened_at, last_sequence, last_hash, document_count,
                  last_checkpoint_sequence, last_checkpoint_at, expired, version)
             VALUES (@segment, @tenantId, @attributes, @openedAt, @lastSequence, @lastHash, @documentCount,
                 @lastCheckpointSequence, @lastCheckpointAt, @expired, @version);
             """);
        command.Parameters.AddWithValue("@segment", updated.Info.Key);
        AddNullableParameter(command, "@tenantId", updated.Info.TenantId);
        command.Parameters.AddWithValue("@attributes", JsonSerializer.Serialize(updated.Info.Attributes, JsonOptions));
        command.Parameters.AddWithValue("@openedAt", SqliteValueEncoding.ToUtcTicks(updated.Info.OpenedAt));
        command.Parameters.AddWithValue("@lastSequence", updated.LastSequence);
        AddNullableParameter(command, "@lastHash", updated.LastHash);
        command.Parameters.AddWithValue("@documentCount", updated.Count);
        AddNullableParameter(command, "@lastCheckpointSequence", updated.LastCheckpointSequence);
        AddNullableParameter(
            command,
            "@lastCheckpointAt",
            SqliteValueEncoding.ToNullableUtcTicks(updated.LastCheckpointAt));
        command.Parameters.AddWithValue("@expired", updated.Expired ? 1 : 0);
        command.Parameters.AddWithValue("@version", updated.Version);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Moves a stored head to its position after an append, keeping the stored identity.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active SQLite transaction, or <see langword="null" />.</param>
    /// <param name="updated">The head after the append.</param>
    /// <param name="cancellationToken">The token used to cancel the update.</param>
    /// <returns>A task representing the asynchronous update.</returns>
    /// <remarks>
    ///     The tenant, the attributes, and when the segment opened stay as stored: the engine carries them
    ///     unchanged on every later append, so writing them again could only diverge them. The first append
    ///     stores them through <see cref="InsertHeadAsync" /> instead.
    /// </remarks>
    private async ValueTask UpdateHeadAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        AuditSegmentHead updated,
        CancellationToken cancellationToken)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            $"""
             UPDATE {_headsTable}
             SET last_sequence = @lastSequence,
                 last_hash = @lastHash,
                 document_count = @documentCount,
                 last_checkpoint_sequence = @lastCheckpointSequence,
                 last_checkpoint_at = @lastCheckpointAt,
                 expired = @expired,
                 version = @version
             WHERE segment = @segment;
             """);
        command.Parameters.AddWithValue("@segment", updated.Info.Key);
        command.Parameters.AddWithValue("@lastSequence", updated.LastSequence);
        AddNullableParameter(command, "@lastHash", updated.LastHash);
        command.Parameters.AddWithValue("@documentCount", updated.Count);
        AddNullableParameter(command, "@lastCheckpointSequence", updated.LastCheckpointSequence);
        AddNullableParameter(
            command,
            "@lastCheckpointAt",
            SqliteValueEncoding.ToNullableUtcTicks(updated.LastCheckpointAt));
        command.Parameters.AddWithValue("@expired", updated.Expired ? 1 : 0);
        command.Parameters.AddWithValue("@version", updated.Version);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Writes linked documents: staged rows are linked in place by identity, new rows are inserted.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active SQLite transaction, or <see langword="null" />.</param>
    /// <param name="segment">The segment the append targets.</param>
    /// <param name="documents">The linked documents to write, in ascending sequence order.</param>
    /// <param name="cancellationToken">The token used to cancel the writes.</param>
    /// <returns>A task representing the asynchronous writes.</returns>
    /// <exception cref="InvalidOperationException">
    ///     A document is already linked, or its staged row belongs to another segment.
    /// </exception>
    /// <remarks>
    ///     The staged timestamp stays as originally staged when a staged row is linked in place: it records when
    ///     the record arrived, not when it linked. A document with no staged row, such as a genesis document,
    ///     is stamped now.
    /// </remarks>
    private async ValueTask PersistLinkedDocumentsAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string segment,
        IReadOnlyList<TDocument> documents,
        CancellationToken cancellationToken)
    {
        foreach (var document in documents)
        {
            var key = DocumentKey(document);

            using var command = CreateCommand(
                connection,
                transaction,
                $"""
                 INSERT INTO {_recordsTable}
                     (document_key, segment, sequence, previous_hash, hash, hash_scheme, tenant_id, document, staged_at)
                 VALUES (@key, @segment, @sequence, @previousHash, @hash, @hashScheme, @tenantId, @document, @stagedAt)
                 ON CONFLICT (document_key) DO UPDATE SET
                     segment = excluded.segment,
                     sequence = excluded.sequence,
                     previous_hash = excluded.previous_hash,
                     hash = excluded.hash,
                     hash_scheme = excluded.hash_scheme,
                     tenant_id = excluded.tenant_id,
                     document = excluded.document
                 WHERE {_recordsTable}.sequence = 0 AND {_recordsTable}.segment = @segment;
                 """);
            command.Parameters.AddWithValue("@key", key);
            command.Parameters.AddWithValue("@segment", segment);
            command.Parameters.AddWithValue("@sequence", document.Sequence);
            AddNullableParameter(command, "@previousHash", document.PreviousHash);
            AddNullableParameter(command, "@hash", document.Hash);
            AddNullableParameter(command, "@hashScheme", document.HashScheme);
            AddNullableParameter(command, "@tenantId", DocumentTenant(document));
            command.Parameters.AddWithValue("@document", JsonSerializer.Serialize(document, JsonOptions));
            command.Parameters.AddWithValue("@stagedAt", SqliteValueEncoding.ToUtcTicks(_clock.GetUtcNow()));

            var written = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            if (written == 0)
            {
                throw new InvalidOperationException(
                    $"The audit document '{key}' is already linked or was staged in another segment, so it cannot " +
                    $"be appended to '{segment}'. Repositioning a committed record would rewrite the chain suffix.");
            }
        }
    }

    /// <summary>
    ///     Fails when an append carries a document of another segment or a sequence that does not increase.
    /// </summary>
    /// <param name="segment">The segment the append targets.</param>
    /// <param name="documents">The documents the append carries.</param>
    /// <exception cref="InvalidOperationException">A document belongs to another segment or breaks the order.</exception>
    private static void ThrowIfUnexpectedDocuments(string segment, IReadOnlyList<TDocument> documents)
    {
        var previous = 0L;

        foreach (var document in documents)
        {
            if (!string.Equals(document.Segment, segment, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"The audit document carries segment '{document.Segment}' but the append targets '{segment}'.");
            }

            if (document.Sequence <= previous)
            {
                throw new InvalidOperationException(
                    $"The audit documents of segment '{segment}' must carry strictly increasing sequences, but sequence {document.Sequence} follows {previous}.");
            }

            previous = document.Sequence;
        }
    }

    /// <summary>
    ///     Lists the segments a filter matches, ignoring whether they expired.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active SQLite transaction, or <see langword="null" />.</param>
    /// <param name="filter">The segments to match.</param>
    /// <param name="cancellationToken">The token used to cancel the listing.</param>
    /// <returns>The matching segment keys.</returns>
    /// <remarks>
    ///     Erasure leaves nothing identifying, so it matches expired segments with the rest. Attribute
    ///     predicates carry over from <see cref="ListHeadsAsync" />: a segment matches only when it carries
    ///     every named value.
    /// </remarks>
    private async ValueTask<IReadOnlyList<string>> ListMatchingSegmentsAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        AuditSegmentFilter filter,
        CancellationToken cancellationToken)
    {
        var sql = new StringBuilder();
        sql.Append(
            CultureInfo.InvariantCulture,
            $"""
             SELECT segment
             FROM {_headsTable}
             WHERE 1 = 1
             """);

        if (filter.TenantId is not null)
        {
            sql.Append(" AND tenant_id = @tenantId");
        }

        AppendAttributePredicates(sql, filter.Attributes);

        if (filter.OpenedBefore.HasValue)
        {
            sql.Append(" AND opened_at < @openedBefore");
        }

        sql.Append(';');

        using var command = CreateCommand(connection, transaction, sql.ToString());
        AddFilterParameters(command, filter);

        List<string> matched = [];

        var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                matched.Add(reader.GetString(0));
            }
        }

        return matched;
    }

    /// <summary>
    ///     Appends SQLite <c>json_each</c> containment predicates for each attribute in <paramref name="attributes" />.
    /// </summary>
    /// <param name="sql">The SQL builder receiving the predicates.</param>
    /// <param name="attributes">The required segment attributes, or <see langword="null" />.</param>
    private static void AppendAttributePredicates(
        StringBuilder sql,
        IReadOnlyDictionary<string, string>? attributes)
    {
        if (attributes is null)
        {
            return;
        }

        for (var attributeIndex = 0; attributeIndex < attributes.Count; attributeIndex++)
        {
            sql.Append(
                CultureInfo.InvariantCulture,
                $" AND EXISTS (SELECT 1 FROM json_each(attributes) AS attr WHERE attr.key = @attributeKey{attributeIndex} AND attr.value = @attributeValue{attributeIndex})");
        }
    }

    /// <summary>
    ///     Adds SQL parameters for tenant, attributes, and opened-before predicates on a segment filter.
    /// </summary>
    /// <param name="command">The command receiving the parameters.</param>
    /// <param name="filter">The segment filter.</param>
    private static void AddFilterParameters(SqliteCommand command, AuditSegmentFilter filter)
    {
        if (filter.TenantId is not null)
        {
            command.Parameters.AddWithValue("@tenantId", filter.TenantId);
        }

        if (filter.Attributes is not null)
        {
            var attributeIndex = 0;

            foreach (var pair in filter.Attributes)
            {
                command.Parameters.AddWithValue($"@attributeKey{attributeIndex}", pair.Key);
                command.Parameters.AddWithValue($"@attributeValue{attributeIndex}", pair.Value);
                attributeIndex++;
            }
        }

        if (filter.OpenedBefore.HasValue)
        {
            command.Parameters.AddWithValue("@openedBefore", SqliteValueEncoding.ToUtcTicks(filter.OpenedBefore.Value));
        }
    }

    /// <summary>
    ///     Returns the text identity of a stored document.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <returns>
    ///     The lowercase <c>"D"</c> UUID string when the identity is a <see cref="Guid" />, or the invariant-culture
    ///     string representation otherwise.
    /// </returns>
    /// <exception cref="InvalidOperationException">The document carries no identity.</exception>
    private string DocumentKey(TDocument document)
    {
        var value = _identityProperty.GetValue(document);

        if (value is null)
        {
            throw new InvalidOperationException(
                $"The audit document of type '{typeof(TDocument).FullName}' carries no identity. Assign its 'Id' before staging it.");
        }

        if (value is Guid guid)
        {
            return SqliteValueEncoding.FormatGuid(guid);
        }

        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
    }

    /// <summary>
    ///     Returns the tenant a stored document belongs to, when the document type carries one.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <returns>The tenant, or <see langword="null" /> when the type carries no tenant.</returns>
    private string? DocumentTenant(TDocument document)
    {
        if (_tenantProperty is null)
        {
            return null;
        }

        var tenant = _tenantProperty.GetValue(document) as string;

        return string.IsNullOrWhiteSpace(tenant) ? null : tenant;
    }

    /// <summary>
    ///     Resolves the readable identity property of the stored document type.
    /// </summary>
    /// <returns>The <c>Id</c> property, matched case-insensitively.</returns>
    /// <exception cref="InvalidOperationException">The stored document type carries no readable <c>Id</c>.</exception>
    private static PropertyInfo ResolveIdentityProperty()
    {
        var property = typeof(TDocument).GetProperty(
            "Id",
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

        if (property is null || !property.CanRead)
        {
            throw new InvalidOperationException(
                $"The audit document type '{typeof(TDocument).FullName}' carries no readable 'Id' property. " +
                "SQLite audit documents need an identity, so staged documents can be ordered, matched, and erased.");
        }

        return property;
    }

    /// <summary>
    ///     Resolves the readable tenant property of the stored document type, when it has one.
    /// </summary>
    /// <returns>The string <c>TenantId</c> property, or <see langword="null" /> when the type carries none.</returns>
    private static PropertyInfo? ResolveTenantProperty()
    {
        var property = typeof(TDocument).GetProperty(
            "TenantId",
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

        if (property is null || !property.CanRead || property.PropertyType != typeof(string))
        {
            return null;
        }

        return property;
    }

    /// <summary>
    ///     Deserializes one stored document.
    /// </summary>
    /// <param name="json">The stored JSON document.</param>
    /// <param name="key">The document identity, named when deserialization fails.</param>
    /// <param name="segment">The segment the document was read from, named when deserialization fails.</param>
    /// <returns>The document.</returns>
    /// <exception cref="InvalidOperationException">The stored JSON does not deserialize to a document.</exception>
    private static TDocument DeserializeDocument(string json, string key, string segment)
    {
        return JsonSerializer.Deserialize<TDocument>(json, JsonOptions)
            ?? throw new InvalidOperationException(
                $"The stored audit document '{key}' of segment '{segment}' does not deserialize to '{typeof(TDocument).FullName}'.");
    }

    /// <summary>
    ///     Reads one head row.
    /// </summary>
    /// <param name="reader">The reader positioned on the head row to read.</param>
    /// <returns>The head.</returns>
    private static AuditSegmentHead MapHead(SqliteDataReader reader)
    {
        var attributes = JsonSerializer.Deserialize<Dictionary<string, string>>(
                reader.GetString(2),
                JsonOptions)
            ?? new Dictionary<string, string>(StringComparer.Ordinal);

        var info = new AuditSegmentInfo(
            reader.GetString(0),
            GetNullableString(reader, 1),
            attributes,
            SqliteValueEncoding.FromUtcTicks(reader.GetInt64(3)));

        return new AuditSegmentHead(
            info,
            reader.GetInt64(4),
            GetNullableString(reader, 5),
            reader.GetInt64(6),
            GetNullableInt64(reader, 7),
            SqliteValueEncoding.FromNullableUtcTicks(GetNullableInt64(reader, 8)),
            reader.GetInt64(9) != 0,
            reader.GetInt64(10));
    }

    /// <summary>
    ///     Reads one checkpoint row.
    /// </summary>
    /// <param name="reader">The reader positioned on the checkpoint row to read.</param>
    /// <returns>The checkpoint.</returns>
    private static AuditCheckpoint MapCheckpoint(SqliteDataReader reader)
    {
        var scheme = GetNullableString(reader, 8);
        var value = GetNullableString(reader, 9);
        var signatures = JsonSerializer.Deserialize<List<AuditCheckpointSignature>>(
                reader.GetString(14),
                JsonOptions)
            ?? [];

        return new AuditCheckpoint(
            SqliteValueEncoding.ParseGuid(reader.GetString(0)),
            reader.GetString(1),
            reader.GetInt64(2),
            reader.GetInt64(3),
            reader.GetString(4),
            reader.GetString(5),
            (AuditCheckpointKind) reader.GetInt32(6),
            SqliteValueEncoding.FromUtcTicks(reader.GetInt64(7)))
        {
            Signature = scheme is null || value is null ? null : new AuditCheckpointSignature(scheme, value),
            Label = GetNullableString(reader, 10),
            PublishState = (CheckpointPublishState) reader.GetInt32(11),
            PublishAttempts = reader.GetInt32(12),
            LastPublishError = GetNullableString(reader, 13),
            Signatures = signatures
        };
    }

    /// <summary>
    ///     Creates a <see cref="SqliteCommand" /> bound to <paramref name="connection" /> and optional
    ///     <paramref name="transaction" />.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active transaction, or <see langword="null" />.</param>
    /// <param name="sql">The SQL command text.</param>
    /// <returns>The configured command.</returns>
    private static SqliteCommand CreateCommand(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    /// <summary>
    ///     Reads an optional text column.
    /// </summary>
    /// <param name="reader">The reader positioned on the row to read.</param>
    /// <param name="ordinal">The column ordinal.</param>
    /// <returns>The string when the column is not database null; otherwise, <see langword="null" />.</returns>
    private static string? GetNullableString(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    /// <summary>
    ///     Reads an optional 64-bit integer column.
    /// </summary>
    /// <param name="reader">The reader positioned on the row to read.</param>
    /// <param name="ordinal">The column ordinal.</param>
    /// <returns>The value when the column is not database null; otherwise, <see langword="null" />.</returns>
    private static long? GetNullableInt64(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);
    }

    /// <summary>
    ///     Adds a nullable parameter, writing <see cref="DBNull.Value" /> when <paramref name="value" /> is
    ///     <see langword="null" />.
    /// </summary>
    /// <param name="command">The command receiving the parameter.</param>
    /// <param name="name">The parameter name.</param>
    /// <param name="value">The value, or <see langword="null" /> for database null.</param>
    private static void AddNullableParameter(SqliteCommand command, string name, object? value)
    {
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
    }

    /// <summary>
    ///     Decides whether a SQLite exception reports a lost head write race or unique sequence conflict.
    /// </summary>
    /// <param name="exception">The SQLite exception raised during <see cref="AppendAsync" />.</param>
    /// <returns>
    ///     <see langword="true" /> for a primary-key/unique constraint violation or snapshot conflict; otherwise,
    ///     <see langword="false" />.
    /// </returns>
    private static bool IsHeadWriteConflict(SqliteException exception)
    {
        if (exception.SqliteExtendedErrorCode is SqliteConstraintPrimaryKey or SqliteConstraintUnique or SqliteBusySnapshot)
        {
            return true;
        }

        return exception.SqliteErrorCode == SqliteConstraint &&
               (exception.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase) ||
                exception.Message.Contains("PRIMARY KEY constraint failed", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Holds the connection (and optional borrowed transaction) used by a read operation, disposing owned leases
    ///     on completion.
    /// </summary>
    private sealed class AuditReadScope : IAsyncDisposable
    {
        /// <summary>
        ///     The leased connection owned by this scope, or <see langword="null" /> when borrowing a caller connection.
        /// </summary>
        private readonly SqliteConnectionLease? _lease;

        /// <summary>
        ///     Tracks whether this scope has already been disposed.
        /// </summary>
        private bool _disposed;

        /// <summary>
        ///     Initializes a new instance of the <see cref="AuditReadScope" /> class.
        /// </summary>
        /// <param name="connection">The SQLite connection commands execute on.</param>
        /// <param name="transaction">The borrowed SQLite transaction, or <see langword="null" />.</param>
        /// <param name="lease">The leased connection to dispose when done, or <see langword="null" />.</param>
        private AuditReadScope(
            SqliteConnection connection,
            SqliteTransaction? transaction,
            SqliteConnectionLease? lease)
        {
            Connection = connection;
            Transaction = transaction;
            _lease = lease;
        }

        /// <summary>
        ///     Gets the open SQLite connection.
        /// </summary>
        public SqliteConnection Connection { get; }

        /// <summary>
        ///     Gets the borrowed SQLite transaction, or <see langword="null" />.
        /// </summary>
        public SqliteTransaction? Transaction { get; }

        /// <summary>
        ///     Creates a read scope borrowing a caller-owned connection and transaction.
        /// </summary>
        /// <param name="connection">The borrowed open connection.</param>
        /// <param name="transaction">The borrowed transaction.</param>
        /// <returns>The read scope.</returns>
        public static AuditReadScope FromBorrowed(SqliteConnection connection, SqliteTransaction transaction)
        {
            return new AuditReadScope(connection, transaction, null);
        }

        /// <summary>
        ///     Creates a read scope owning a <see cref="SqliteConnectionLease" />.
        /// </summary>
        /// <param name="lease">The leased connection.</param>
        /// <returns>The read scope.</returns>
        public static AuditReadScope FromLease(SqliteConnectionLease lease)
        {
            return new AuditReadScope(lease.Connection, null, lease);
        }

        /// <summary>
        ///     Creates a command bound to the scope connection and borrowed transaction.
        /// </summary>
        /// <param name="sql">The SQL text.</param>
        /// <returns>The configured command.</returns>
        public SqliteCommand CreateCommand(string sql)
        {
            return SqliteAuditChainStore<TDocument>.CreateCommand(Connection, Transaction, sql);
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return ValueTask.CompletedTask;
            }

            _disposed = true;
            return _lease is not null ? _lease.DisposeAsync() : ValueTask.CompletedTask;
        }
    }
}
