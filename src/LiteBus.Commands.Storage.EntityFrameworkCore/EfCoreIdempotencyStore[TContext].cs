using System;
using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore.Stores;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LiteBus.Commands.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core command idempotency store supporting both ambient <see cref="DbContext" /> transactions
///     and standalone factory-per-operation execution.
/// </summary>
/// <typeparam name="TContext">The application database context type implementing <see cref="IIdempotencyDbContext" />.</typeparam>
public sealed class EfCoreIdempotencyStore<TContext> : IIdempotencyStore
    where TContext : DbContext, IIdempotencyDbContext
{
    /// <summary>
    ///     Serializes in-memory idempotency operations across all store instances in the current process.
    /// </summary>
    private static readonly SemaphoreSlim InMemoryLock = new(1, 1);

    /// <summary>
    ///     The optional scoped database context used to participate in ambient transactions.
    /// </summary>
    private readonly TContext? _dbContext;

    /// <summary>
    ///     The optional database context factory used for standalone operations outside an active transaction.
    /// </summary>
    private readonly IDbContextFactory<TContext>? _dbContextFactory;

    /// <summary>
    ///     The validated store options.
    /// </summary>
    private readonly EntityFrameworkCoreIdempotencyStoreOptions _options;

    /// <summary>
    ///     The clock used to stamp claims and evaluate claim timeouts.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Tracks granted claim tokens whose initial claim row was committed outside any ambient transaction.
    /// </summary>
    private readonly ConcurrentDictionary<string, byte> _claimsOutsideTransaction = new(StringComparer.Ordinal);

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreIdempotencyStore{TContext}" /> class bound to a scoped
    ///     <typeparamref name="TContext" /> for ambient transaction participation.
    /// </summary>
    /// <param name="dbContext">The scoped database context.</param>
    /// <param name="options">Optional store options.</param>
    /// <param name="timeProvider">Optional clock used for claim timestamps and timeouts.</param>
    public EfCoreIdempotencyStore(
        TContext dbContext,
        EntityFrameworkCoreIdempotencyStoreOptions? options = null,
        TimeProvider? timeProvider = null)
        : this(dbContext, null, options, timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreIdempotencyStore{TContext}" /> class using a context
    ///     factory for standalone operations.
    /// </summary>
    /// <param name="dbContextFactory">The factory that creates one context per store operation.</param>
    /// <param name="options">Optional store options.</param>
    /// <param name="timeProvider">Optional clock used for claim timestamps and timeouts.</param>
    public EfCoreIdempotencyStore(
        IDbContextFactory<TContext> dbContextFactory,
        EntityFrameworkCoreIdempotencyStoreOptions? options = null,
        TimeProvider? timeProvider = null)
        : this(null, dbContextFactory, options, timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreIdempotencyStore{TContext}" /> class with an optional
    ///     scoped context and optional factory.
    /// </summary>
    /// <param name="dbContext">The optional scoped database context.</param>
    /// <param name="dbContextFactory">The optional database context factory.</param>
    /// <param name="options">Optional store options.</param>
    /// <param name="timeProvider">Optional clock used for claim timestamps and timeouts.</param>
    internal EfCoreIdempotencyStore(
        TContext? dbContext,
        IDbContextFactory<TContext>? dbContextFactory,
        EntityFrameworkCoreIdempotencyStoreOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        if (dbContext is null && dbContextFactory is null)
        {
            throw new ArgumentNullException(nameof(dbContext), "Either a DbContext or an IDbContextFactory must be supplied.");
        }

        options ??= new EntityFrameworkCoreIdempotencyStoreOptions();
        options.Validate();

        _dbContext = dbContext;
        _dbContextFactory = dbContextFactory;
        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<IdempotencyClaim> TryClaimAsync(
        string key,
        string? fingerprint,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var useAmbient = _dbContext is not null && (_dbContext.Database.CurrentTransaction is not null || _dbContextFactory is null);
        TContext? ownedContext = null;

        try
        {
            var dbContext = useAmbient
                ? _dbContext!
                : (ownedContext = await _dbContextFactory!.CreateDbContextAsync(cancellationToken).ConfigureAwait(false));

            var inAmbientTransaction = dbContext.Database.CurrentTransaction is not null;
            var provider = EfCoreProviderResolver.Resolve(dbContext, _options.Provider);

            var claim = provider switch
            {
                EfCoreStorageProvider.Sqlite => await TryClaimSqliteAsync(dbContext, key, fingerprint, cancellationToken).ConfigureAwait(false),
                EfCoreStorageProvider.InMemory => await TryClaimInMemoryAsync(dbContext, key, fingerprint, cancellationToken).ConfigureAwait(false),
                _ => await TryClaimPortableRelationalAsync(dbContext, key, fingerprint, cancellationToken).ConfigureAwait(false)
            };

            if (claim.Outcome == IdempotencyClaimOutcome.Granted && !inAmbientTransaction && claim.ClaimToken is { } token)
            {
                _claimsOutsideTransaction[CreateClaimScopeKey(key, token)] = 0;
            }

            return claim;
        }
        finally
        {
            if (ownedContext is not null)
            {
                await ownedContext.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async Task CompleteAsync(
        string key,
        string claimToken,
        string? payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(claimToken);

        _claimsOutsideTransaction.TryRemove(CreateClaimScopeKey(key, claimToken), out _);

        var useAmbient = _dbContext is not null && (_dbContext.Database.CurrentTransaction is not null || _dbContextFactory is null);
        TContext? ownedContext = null;

        try
        {
            var dbContext = useAmbient
                ? _dbContext!
                : (ownedContext = await _dbContextFactory!.CreateDbContextAsync(cancellationToken).ConfigureAwait(false));

            var now = _timeProvider.GetUtcNow();

            if (EfCoreBulkUpdateCapabilities.SupportsExecuteUpdate(dbContext))
            {
                await dbContext.Set<IdempotencyRecordEntity>()
                    .Where(record => record.IdempotencyKey == key && record.ClaimToken == claimToken)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(record => record.Payload, payload)
                            .SetProperty(record => record.IsCompleted, true)
                            .SetProperty(record => record.CompletedAt, now),
                        cancellationToken)
                    .ConfigureAwait(false);

                return;
            }

            await InMemoryLock.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                var entity = await dbContext.Set<IdempotencyRecordEntity>()
                    .SingleOrDefaultAsync(
                        record => record.IdempotencyKey == key && record.ClaimToken == claimToken,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (entity is null)
                {
                    return;
                }

                entity.Payload = payload;
                entity.IsCompleted = true;
                entity.CompletedAt = now;

                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                dbContext.Entry(entity).State = EntityState.Detached;
            }
            finally
            {
                InMemoryLock.Release();
            }
        }
        finally
        {
            if (ownedContext is not null)
            {
                await ownedContext.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async Task ReleaseAsync(
        string key,
        string claimToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(claimToken);

        var claimedOutsideTransaction = _claimsOutsideTransaction.TryRemove(CreateClaimScopeKey(key, claimToken), out _);
        var hasAmbientTransaction = _dbContext?.Database.CurrentTransaction is not null;
        var ambientProvider = _dbContext is null
            ? (EfCoreStorageProvider?) null
            : EfCoreProviderResolver.Resolve(_dbContext, _options.Provider);

        // When the claim was committed outside the unit-of-work transaction, deleting via a separate factory context
        // prevents a subsequent RollbackAsync from undoing the release. On SQLite, however, an active write
        // transaction holds the database lock, so opening a second connection would hit SQLITE_BUSY.
        var useFactory = _dbContextFactory is not null &&
                         (!hasAmbientTransaction ||
                          (claimedOutsideTransaction && ambientProvider != EfCoreStorageProvider.Sqlite));

        TContext? ownedContext = null;

        try
        {
            var dbContext = useFactory
                ? (ownedContext = await _dbContextFactory!.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
                : _dbContext!;

            if (EfCoreBulkUpdateCapabilities.SupportsExecuteUpdate(dbContext))
            {
                await dbContext.Set<IdempotencyRecordEntity>()
                    .Where(record => record.IdempotencyKey == key && !record.IsCompleted && record.ClaimToken == claimToken)
                    .ExecuteDeleteAsync(cancellationToken)
                    .ConfigureAwait(false);

                return;
            }

            await InMemoryLock.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                var entity = await dbContext.Set<IdempotencyRecordEntity>()
                    .SingleOrDefaultAsync(
                        record => record.IdempotencyKey == key && !record.IsCompleted && record.ClaimToken == claimToken,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (entity is null)
                {
                    return;
                }

                dbContext.Set<IdempotencyRecordEntity>().Remove(entity);
                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                InMemoryLock.Release();
            }
        }
        finally
        {
            if (ownedContext is not null)
            {
                await ownedContext.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Claims a key on SQLite using <c>BEGIN IMMEDIATE</c>, <c>INSERT ... ON CONFLICT DO NOTHING</c>, and CAS stale takeover.
    /// </summary>
    /// <param name="dbContext">The SQLite database context.</param>
    /// <param name="key">The scoped idempotency key.</param>
    /// <param name="fingerprint">The optional content fingerprint.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The claim outcome.</returns>
    private async Task<IdempotencyClaim> TryClaimSqliteAsync(
        DbContext dbContext,
        string key,
        string? fingerprint,
        CancellationToken cancellationToken)
    {
        var metadata = ResolveSqliteMetadata(dbContext);
        var connection = dbContext.Database.GetDbConnection();
        var shouldClose = connection.State == ConnectionState.Closed;

        if (shouldClose)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        var startedTransaction = false;

        try
        {
            if (dbContext.Database.CurrentTransaction is null)
            {
                using var beginCommand = connection.CreateCommand();
                beginCommand.CommandText = "BEGIN IMMEDIATE;";
                await beginCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                startedTransaction = true;
            }

            var dbTransaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var now = _timeProvider.GetUtcNow();
                var claimToken = Guid.NewGuid().ToString("N");

                using (var insertCommand = connection.CreateCommand())
                {
                    insertCommand.Transaction = dbTransaction;
                    insertCommand.CommandText =
                        $"INSERT INTO {metadata.QualifiedTableName} " +
                        $"({metadata.KeyColumn}, {metadata.FingerprintColumn}, {metadata.IsCompletedColumn}, {metadata.ClaimedAtColumn}, {metadata.ClaimTokenColumn}) " +
                        "VALUES (@key, @fingerprint, 0, @claimedAt, @claimToken) " +
                        $"ON CONFLICT ({metadata.KeyColumn}) DO NOTHING;";

                    AddParameter(insertCommand, "@key", key);
                    AddParameter(insertCommand, "@fingerprint", (object?) fingerprint ?? DBNull.Value);
                    AddParameter(insertCommand, "@claimedAt", metadata.UsesTicks ? now.UtcTicks : now);
                    AddParameter(insertCommand, "@claimToken", claimToken);

                    var inserted = await insertCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

                    if (inserted == 1)
                    {
                        await CommitIfStartedAsync(connection, startedTransaction).ConfigureAwait(false);
                        startedTransaction = false;
                        return IdempotencyClaim.Granted(claimToken);
                    }
                }

                string? payload;
                bool isCompleted;
                string? storedFingerprint;
                object rawClaimedAt;
                DateTimeOffset claimedAt;

                using (var selectCommand = connection.CreateCommand())
                {
                    selectCommand.Transaction = dbTransaction;
                    selectCommand.CommandText =
                        $"SELECT {metadata.PayloadColumn}, {metadata.IsCompletedColumn}, {metadata.FingerprintColumn}, {metadata.ClaimedAtColumn} " +
                        $"FROM {metadata.QualifiedTableName} " +
                        $"WHERE {metadata.KeyColumn} = @key " +
                        "LIMIT 1;";

                    AddParameter(selectCommand, "@key", key);

                    using var reader = await selectCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

                    if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        continue;
                    }

                    payload = reader.IsDBNull(0) ? null : reader.GetString(0);
                    isCompleted = Convert.ToBoolean(reader.GetValue(1), CultureInfo.InvariantCulture);
                    storedFingerprint = reader.IsDBNull(2) ? null : reader.GetString(2);
                    rawClaimedAt = reader.GetValue(3);
                    claimedAt = ConvertToUtc(rawClaimedAt, metadata.UsesTicks);
                }

                if (isCompleted)
                {
                    await CommitIfStartedAsync(connection, startedTransaction).ConfigureAwait(false);
                    startedTransaction = false;
                    return ResolveCompletedClaim(storedFingerprint, fingerprint, payload);
                }

                if (now - claimedAt <= _options.ClaimTimeout)
                {
                    await CommitIfStartedAsync(connection, startedTransaction).ConfigureAwait(false);
                    startedTransaction = false;
                    return IdempotencyClaim.InFlight;
                }

                var takeoverToken = Guid.NewGuid().ToString("N");
                var takeoverNow = _timeProvider.GetUtcNow();

                using var takeoverCommand = connection.CreateCommand();
                takeoverCommand.Transaction = dbTransaction;
                takeoverCommand.CommandText =
                    $"UPDATE {metadata.QualifiedTableName} " +
                    $"SET {metadata.FingerprintColumn} = @fingerprint, " +
                    $"{metadata.ClaimedAtColumn} = @claimedAt, " +
                    $"{metadata.ClaimTokenColumn} = @claimToken " +
                    $"WHERE {metadata.KeyColumn} = @key " +
                    $"AND {metadata.IsCompletedColumn} = 0 " +
                    $"AND {metadata.ClaimedAtColumn} = @previousClaimedAt;";

                AddParameter(takeoverCommand, "@fingerprint", (object?) fingerprint ?? DBNull.Value);
                AddParameter(takeoverCommand, "@claimedAt", metadata.UsesTicks ? takeoverNow.UtcTicks : takeoverNow);
                AddParameter(takeoverCommand, "@claimToken", takeoverToken);
                AddParameter(takeoverCommand, "@key", key);
                AddParameter(takeoverCommand, "@previousClaimedAt", rawClaimedAt);

                var taken = await takeoverCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

                if (taken == 1)
                {
                    await CommitIfStartedAsync(connection, startedTransaction).ConfigureAwait(false);
                    startedTransaction = false;
                    return IdempotencyClaim.Granted(takeoverToken);
                }
            }
        }
        catch
        {
            if (startedTransaction)
            {
                using var rollbackCommand = connection.CreateCommand();
                rollbackCommand.CommandText = "ROLLBACK;";
                await rollbackCommand.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }
        finally
        {
            if (shouldClose)
            {
                await dbContext.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Claims a key on relational providers other than SQLite using unique-violation detection and CAS takeover.
    /// </summary>
    /// <param name="dbContext">The database context.</param>
    /// <param name="key">The scoped idempotency key.</param>
    /// <param name="fingerprint">The optional content fingerprint.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The claim outcome.</returns>
    /// <remarks>
    ///     When the insert runs inside an ambient transaction, the attempt runs under a savepoint that is rolled back
    ///     on a unique violation before the existing row is read. PostgreSQL aborts the whole transaction on the
    ///     error (SQLSTATE 25P02), so without the savepoint the follow-up lookup on the same context would fail
    ///     instead of returning the completed, mismatched or in-flight outcome.
    /// </remarks>
    private async Task<IdempotencyClaim> TryClaimPortableRelationalAsync(
        DbContext dbContext,
        string key,
        string? fingerprint,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var now = _timeProvider.GetUtcNow();
            var claimToken = Guid.NewGuid().ToString("N");
            var entity = new IdempotencyRecordEntity
            {
                IdempotencyKey = key,
                Fingerprint = fingerprint,
                IsCompleted = false,
                ClaimedAt = now,
                ClaimToken = claimToken
            };

            var transaction = dbContext.Database.CurrentTransaction;
            string? savepointName = null;

            if (transaction is not null)
            {
                savepointName = "litebus_idempotency_claim_" + Guid.NewGuid().ToString("N");
                await transaction.CreateSavepointAsync(savepointName, cancellationToken).ConfigureAwait(false);
            }

            dbContext.Set<IdempotencyRecordEntity>().Add(entity);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                dbContext.Entry(entity).State = EntityState.Detached;

                if (savepointName is not null)
                {
                    await transaction!.ReleaseSavepointAsync(savepointName, cancellationToken).ConfigureAwait(false);
                }

                return IdempotencyClaim.Granted(claimToken);
            }
            catch (DbUpdateException exception) when (EfCoreUniqueViolation.IsUniqueViolation(exception))
            {
                dbContext.Entry(entity).State = EntityState.Detached;

                if (savepointName is not null)
                {
                    await transaction!.RollbackToSavepointAsync(savepointName, cancellationToken).ConfigureAwait(false);
                    await transaction.ReleaseSavepointAsync(savepointName, cancellationToken).ConfigureAwait(false);
                }
            }

            var existing = await dbContext.Set<IdempotencyRecordEntity>()
                .AsNoTracking()
                .SingleOrDefaultAsync(record => record.IdempotencyKey == key, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                continue;
            }

            if (existing.IsCompleted)
            {
                return ResolveCompletedClaim(existing.Fingerprint, fingerprint, existing.Payload);
            }

            if (now - existing.ClaimedAt <= _options.ClaimTimeout)
            {
                return IdempotencyClaim.InFlight;
            }

            var takeoverToken = Guid.NewGuid().ToString("N");
            var takeoverNow = _timeProvider.GetUtcNow();
            var previousClaimedAt = existing.ClaimedAt;

            var taken = await dbContext.Set<IdempotencyRecordEntity>()
                .Where(record =>
                    record.IdempotencyKey == key &&
                    !record.IsCompleted &&
                    record.ClaimedAt == previousClaimedAt)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(record => record.Fingerprint, fingerprint)
                        .SetProperty(record => record.ClaimedAt, takeoverNow)
                        .SetProperty(record => record.ClaimToken, takeoverToken),
                    cancellationToken)
                .ConfigureAwait(false);

            if (taken == 1)
            {
                return IdempotencyClaim.Granted(takeoverToken);
            }
        }
    }

    /// <summary>
    ///     Claims a key on the non-relational in-memory provider under a process-wide lock.
    /// </summary>
    /// <param name="dbContext">The in-memory database context.</param>
    /// <param name="key">The scoped idempotency key.</param>
    /// <param name="fingerprint">The optional content fingerprint.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The claim outcome.</returns>
    private async Task<IdempotencyClaim> TryClaimInMemoryAsync(
        DbContext dbContext,
        string key,
        string? fingerprint,
        CancellationToken cancellationToken)
    {
        await InMemoryLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var now = _timeProvider.GetUtcNow();
            var existing = await dbContext.Set<IdempotencyRecordEntity>()
                .SingleOrDefaultAsync(record => record.IdempotencyKey == key, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                var claimToken = Guid.NewGuid().ToString("N");
                var entity = new IdempotencyRecordEntity
                {
                    IdempotencyKey = key,
                    Fingerprint = fingerprint,
                    IsCompleted = false,
                    ClaimedAt = now,
                    ClaimToken = claimToken
                };

                dbContext.Set<IdempotencyRecordEntity>().Add(entity);
                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                dbContext.Entry(entity).State = EntityState.Detached;
                return IdempotencyClaim.Granted(claimToken);
            }

            if (existing.IsCompleted)
            {
                dbContext.Entry(existing).State = EntityState.Detached;
                return ResolveCompletedClaim(existing.Fingerprint, fingerprint, existing.Payload);
            }

            if (now - existing.ClaimedAt <= _options.ClaimTimeout)
            {
                dbContext.Entry(existing).State = EntityState.Detached;
                return IdempotencyClaim.InFlight;
            }

            var takeoverToken = Guid.NewGuid().ToString("N");
            existing.Fingerprint = fingerprint;
            existing.ClaimedAt = now;
            existing.ClaimToken = takeoverToken;

            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            dbContext.Entry(existing).State = EntityState.Detached;
            return IdempotencyClaim.Granted(takeoverToken);
        }
        finally
        {
            InMemoryLock.Release();
        }
    }

    /// <summary>
    ///     Resolves the outcome for a completed idempotency record, checking optional fingerprints.
    /// </summary>
    /// <param name="storedFingerprint">The fingerprint stored with the original claim.</param>
    /// <param name="incomingFingerprint">The fingerprint supplied by the repeat request.</param>
    /// <param name="payload">The stored serialized result payload.</param>
    /// <returns>
    ///     <see cref="IdempotencyClaim.FingerprintMismatch" /> when both fingerprints are non-null and differ;
    ///     otherwise, <see cref="IdempotencyClaim.AlreadyCompleted(string?)" />.
    /// </returns>
    private static IdempotencyClaim ResolveCompletedClaim(
        string? storedFingerprint,
        string? incomingFingerprint,
        string? payload)
    {
        if (storedFingerprint is not null &&
            incomingFingerprint is not null &&
            !string.Equals(storedFingerprint, incomingFingerprint, StringComparison.Ordinal))
        {
            return IdempotencyClaim.FingerprintMismatch;
        }

        return IdempotencyClaim.AlreadyCompleted(payload);
    }

    /// <summary>
    ///     Commits the SQLite transaction when this operation opened it.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="startedTransaction">Whether this call executed <c>BEGIN IMMEDIATE</c>.</param>
    /// <returns>A task representing the asynchronous commit operation.</returns>
    private static async Task CommitIfStartedAsync(DbConnection connection, bool startedTransaction)
    {
        if (!startedTransaction)
        {
            return;
        }

        using var commitCommand = connection.CreateCommand();
        commitCommand.CommandText = "COMMIT;";
        await commitCommand.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///     Resolves quoted table and column names and timestamp encoding for SQLite commands.
    /// </summary>
    /// <param name="dbContext">The database context whose model describes <see cref="IdempotencyRecordEntity" />.</param>
    /// <returns>The resolved SQLite table metadata.</returns>
    private SqliteTableMetadata ResolveSqliteMetadata(DbContext dbContext)
    {
        var entityType = dbContext.Model.FindEntityType(typeof(IdempotencyRecordEntity));
        var tableName = entityType?.GetTableName() ?? _options.TableName;
        var qualifiedTableName = EfCoreRelationalTableQualifier.Qualify(EfCoreStorageProvider.Sqlite, string.Empty, tableName);

        var claimedAtProperty = entityType?.FindProperty(nameof(IdempotencyRecordEntity.ClaimedAt));
        var usesTicks = claimedAtProperty?.GetValueConverter()?.ProviderClrType == typeof(long);

        return new SqliteTableMetadata(
            qualifiedTableName,
            QuoteSqliteIdentifier(entityType?.FindProperty(nameof(IdempotencyRecordEntity.IdempotencyKey))?.GetColumnName() ?? "idempotency_key"),
            QuoteSqliteIdentifier(entityType?.FindProperty(nameof(IdempotencyRecordEntity.Payload))?.GetColumnName() ?? "payload"),
            QuoteSqliteIdentifier(entityType?.FindProperty(nameof(IdempotencyRecordEntity.Fingerprint))?.GetColumnName() ?? "fingerprint"),
            QuoteSqliteIdentifier(entityType?.FindProperty(nameof(IdempotencyRecordEntity.IsCompleted))?.GetColumnName() ?? "is_completed"),
            QuoteSqliteIdentifier(claimedAtProperty?.GetColumnName() ?? "claimed_at"),
            QuoteSqliteIdentifier(entityType?.FindProperty(nameof(IdempotencyRecordEntity.ClaimToken))?.GetColumnName() ?? "claim_token"),
            usesTicks);
    }

    /// <summary>
    ///     Quotes one SQLite identifier safely.
    /// </summary>
    /// <param name="identifier">The unquoted column identifier.</param>
    /// <returns>The double-quoted SQLite identifier.</returns>
    private static string QuoteSqliteIdentifier(string identifier)
    {
        return $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    /// <summary>
    ///     Adds a named parameter to an ADO.NET command.
    /// </summary>
    /// <param name="command">The command receiving the parameter.</param>
    /// <param name="name">The parameter name.</param>
    /// <param name="value">The parameter value.</param>
    private static void AddParameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    /// <summary>
    ///     Converts a raw SQLite column value into a UTC <see cref="DateTimeOffset" />.
    /// </summary>
    /// <param name="value">The scalar column value.</param>
    /// <param name="usesTicks">Whether the column stores UTC ticks as an integer.</param>
    /// <returns>The UTC timestamp.</returns>
    private static DateTimeOffset ConvertToUtc(object value, bool usesTicks)
    {
        if (usesTicks && value is long ticks)
        {
            return new DateTimeOffset(ticks, TimeSpan.Zero);
        }

        if (value is DateTimeOffset offset)
        {
            return offset.ToUniversalTime();
        }

        if (value is DateTime dateTime)
        {
            return new DateTimeOffset(DateTime.SpecifyKind(dateTime, DateTimeKind.Utc));
        }

        if (value is long numericTicks)
        {
            return new DateTimeOffset(numericTicks, TimeSpan.Zero);
        }

        if (value is string text && DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            return parsed;
        }

        throw new InvalidOperationException($"Unsupported SQLite timestamp value of type '{value.GetType().FullName}'.");
    }

    /// <summary>
    ///     Builds a composite tracking key for claims committed outside any ambient transaction.
    /// </summary>
    /// <param name="key">The idempotency key.</param>
    /// <param name="claimToken">The fencing claim token.</param>
    /// <returns>The combined dictionary key.</returns>
    private static string CreateClaimScopeKey(string key, string claimToken)
    {
        return string.Concat(key, "\0", claimToken);
    }

    /// <summary>
    ///     Holds resolved SQLite identifiers and timestamp storage format for <see cref="IdempotencyRecordEntity" />.
    /// </summary>
    /// <param name="QualifiedTableName">The quoted SQLite table name.</param>
    /// <param name="KeyColumn">The quoted primary-key column name.</param>
    /// <param name="PayloadColumn">The quoted payload column name.</param>
    /// <param name="FingerprintColumn">The quoted fingerprint column name.</param>
    /// <param name="IsCompletedColumn">The quoted completion flag column name.</param>
    /// <param name="ClaimedAtColumn">The quoted claim timestamp column name.</param>
    /// <param name="ClaimTokenColumn">The quoted claim token column name.</param>
    /// <param name="UsesTicks">Whether timestamp columns store <see cref="long" /> UTC ticks.</param>
    private sealed record SqliteTableMetadata(
        string QualifiedTableName,
        string KeyColumn,
        string PayloadColumn,
        string FingerprintColumn,
        string IsCompletedColumn,
        string ClaimedAtColumn,
        string ClaimTokenColumn,
        bool UsesTicks);
}
