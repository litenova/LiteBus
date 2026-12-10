using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using LiteBus.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore.Stores;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core <see cref="IProjectionTransactionRunner" /> that applies each projection in its own database transaction.
/// </summary>
/// <typeparam name="TContext">The application database context type implementing <see cref="IProjectionDbContext" />.</typeparam>
/// <remarks>
///     Each projection runs in its own transaction with per-event deduplication. Optimistic concurrency
///     conflicts and unique violations from a concurrent first write retry with a fresh context up to
///     <see cref="ProjectionOptions.MaxConcurrencyRetries" /> retries.
/// </remarks>
public sealed class EfCoreProjectionTransactionRunner<TContext> : IProjectionTransactionRunner
    where TContext : DbContext, IProjectionDbContext
{
    /// <summary>
    ///     Creates one database context per projection attempt so a conflicted attempt never poisons its retry.
    /// </summary>
    private readonly Func<CancellationToken, Task<EfCoreProjectionContextLease<TContext>>> _leaseFactory;

    /// <summary>
    ///     The validated store options carrying the provider override.
    /// </summary>
    private readonly EntityFrameworkCoreProjectionStoreOptions _storeOptions;

    /// <summary>
    ///     The validated execution behavior such as optimistic concurrency retry limits.
    /// </summary>
    private readonly ProjectionOptions _options;

    /// <summary>
    ///     The clock used to stamp processed-event markers.
    /// </summary>
    private readonly TimeProvider _clock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreProjectionTransactionRunner{TContext}" /> class using an EF Core context factory.
    /// </summary>
    /// <param name="dbContextFactory">The factory that creates one context per projection attempt.</param>
    /// <param name="storeOptions">Optional projection store options.</param>
    /// <param name="options">Optional projection execution options.</param>
    /// <param name="clock">Optional clock used to stamp processed-event markers.</param>
    public EfCoreProjectionTransactionRunner(IDbContextFactory<TContext> dbContextFactory,
        EntityFrameworkCoreProjectionStoreOptions? storeOptions = null, ProjectionOptions? options = null, TimeProvider? clock = null)
        : this(EfCoreProjectionContextLease<TContext>.FromFactory(dbContextFactory), storeOptions, options, clock)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreProjectionTransactionRunner{TContext}" /> class using the host scope factory.
    /// </summary>
    /// <param name="scopeFactory">The host scope factory that opens one scope per projection attempt.</param>
    /// <param name="storeOptions">Optional projection store options.</param>
    /// <param name="options">Optional projection execution options.</param>
    /// <param name="clock">Optional clock used to stamp processed-event markers.</param>
    public EfCoreProjectionTransactionRunner(IServiceScopeFactory scopeFactory,
        EntityFrameworkCoreProjectionStoreOptions? storeOptions = null, ProjectionOptions? options = null, TimeProvider? clock = null)
        : this(EfCoreProjectionContextLease<TContext>.FromScopeFactory(scopeFactory), storeOptions, options, clock)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreProjectionTransactionRunner{TContext}" /> class using a custom context factory delegate.
    /// </summary>
    /// <param name="contextFactory">The delegate that creates one context per projection attempt.</param>
    /// <param name="storeOptions">Optional projection store options.</param>
    /// <param name="options">Optional projection execution options.</param>
    /// <param name="clock">Optional clock used to stamp processed-event markers.</param>
    public EfCoreProjectionTransactionRunner(Func<CancellationToken, Task<TContext>> contextFactory,
        EntityFrameworkCoreProjectionStoreOptions? storeOptions = null, ProjectionOptions? options = null, TimeProvider? clock = null)
        : this(EfCoreProjectionContextLease<TContext>.FromDelegate(contextFactory), storeOptions, options, clock)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreProjectionTransactionRunner{TContext}" /> class.
    /// </summary>
    /// <param name="leaseFactory">The delegate that leases one context per projection attempt.</param>
    /// <param name="storeOptions">Optional projection store options.</param>
    /// <param name="options">Optional projection execution options.</param>
    /// <param name="clock">Optional clock used to stamp processed-event markers.</param>
    private EfCoreProjectionTransactionRunner(
        Func<CancellationToken, Task<EfCoreProjectionContextLease<TContext>>> leaseFactory,
        EntityFrameworkCoreProjectionStoreOptions? storeOptions,
        ProjectionOptions? options,
        TimeProvider? clock)
    {
        ArgumentNullException.ThrowIfNull(leaseFactory);

        storeOptions ??= new EntityFrameworkCoreProjectionStoreOptions();
        storeOptions.Validate();

        options ??= new ProjectionOptions();
        options.Validate();

        _leaseFactory = leaseFactory;
        _storeOptions = storeOptions;
        _options = options;
        _clock = clock ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task RunStatelessAsync<TReadModel, TKey, TEvent>(string projectionName, string eventId,
        IReadOnlyList<ProjectionWrite<TReadModel, TKey>> writes, CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : notnull
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        ArgumentNullException.ThrowIfNull(writes);

        await ExecuteWithRetryAsync(projectionName, eventId,
            (dbContext, attemptCancellationToken) => EfCoreStatelessWriteApplier.ApplyAsync<TContext, TReadModel, TKey>(
                dbContext, _storeOptions.KeyAccessors, projectionName, writes, attemptCancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task RunStatefulAsync<TReadModel, TKey, TEvent>(string projectionName, string eventId,
        IStatefulProjection<TReadModel, TKey, TEvent> projection, TEvent message, CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : notnull
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(message);

        await ExecuteWithRetryAsync(projectionName, eventId,
            (dbContext, attemptCancellationToken) => EfCoreStatefulWriteApplier.ApplyAsync<TContext, TReadModel, TKey, TEvent>(
                dbContext, _storeOptions.KeyAccessors, projectionName, projection, message, attemptCancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Runs one projection to completion, retrying optimistic concurrency conflicts with a fresh context per retry.
    /// </summary>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="applyAsync">The callback that stages the read-model writes for one attempt.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the projection commits or proves to be a redelivery.</returns>
    private async Task ExecuteWithRetryAsync(string projectionName, string eventId,
        Func<TContext, CancellationToken, Task> applyAsync, CancellationToken cancellationToken)
    {
        var attempts = Math.Max(1, _options.MaxConcurrencyRetries + 1);

        for (var attempt = 0; ; attempt++)
        {
            var lease = await _leaseFactory(cancellationToken).ConfigureAwait(false);

            try
            {
                var provider = EfCoreProviderResolver.Resolve(lease.Context, _storeOptions.Provider);
                await EfCoreProjectionAttemptExecutor.ExecuteAsync(lease.Context, _clock, provider, projectionName, eventId, applyAsync, cancellationToken).ConfigureAwait(false);
                return;
            }
            // A unique violation is the concurrent first-write race: two deliveries insert the same new key, and
            // the loser retries against the winner's committed row instead of failing the projection.
            catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || EfCoreUniqueViolation.IsUniqueViolation(exception))
            {
                if (attempt >= attempts - 1)
                {
                    throw new ProjectionConcurrencyException(projectionName, exception);
                }
            }
            finally
            {
                await lease.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
