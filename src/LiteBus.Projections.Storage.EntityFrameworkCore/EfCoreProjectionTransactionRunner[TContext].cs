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
///     Runs projections against Entity Framework Core, one database transaction per projection attempt.
/// </summary>
/// <typeparam name="TContext">The application database context type implementing <see cref="IProjectionDbContext" />.</typeparam>
/// <remarks>
///     The deduplication marker and the read-model writes commit in one transaction per attempt.
///     Optimistic concurrency conflicts and unique violations from a concurrent first write retry
///     with a fresh context, up to <see cref="ProjectionOptions.MaxConcurrencyRetries" /> retries.
/// </remarks>
public sealed class EfCoreProjectionTransactionRunner<TContext> : IProjectionTransactionRunner
    where TContext : DbContext, IProjectionDbContext
{
    private readonly Func<CancellationToken, Task<EfCoreProjectionContextLease<TContext>>> _leaseFactory;

    private readonly EntityFrameworkCoreProjectionStoreOptions _storeOptions;

    private readonly ProjectionOptions _options;

    private readonly TimeProvider _clock;

    /// <summary>
    ///     Creates a runner that opens one context per attempt through <paramref name="dbContextFactory" />.
    /// </summary>
    /// <param name="dbContextFactory">The factory that creates one context per projection attempt.</param>
    /// <param name="storeOptions">Projection store options, or <see langword="null" /> for defaults. Validated before use.</param>
    /// <param name="options">Projection execution options, or <see langword="null" /> for defaults. Validated before use.</param>
    /// <param name="clock">Clock used to stamp processed-event markers, or <see langword="null" /> for the system clock.</param>
    /// <exception cref="ArgumentNullException"><paramref name="dbContextFactory" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException"><c>TableName</c> in <paramref name="storeOptions" /> is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><c>MaxConcurrencyRetries</c> in <paramref name="options" /> is negative.</exception>
    public EfCoreProjectionTransactionRunner(IDbContextFactory<TContext> dbContextFactory,
        EntityFrameworkCoreProjectionStoreOptions? storeOptions = null, ProjectionOptions? options = null, TimeProvider? clock = null)
        : this(EfCoreProjectionContextLease<TContext>.FromFactory(dbContextFactory), storeOptions, options, clock)
    {
    }

    /// <summary>
    ///     Creates a runner that opens one scope per attempt through <paramref name="scopeFactory" />.
    /// </summary>
    /// <param name="scopeFactory">The host scope factory that opens one scope per projection attempt.</param>
    /// <param name="storeOptions">Projection store options, or <see langword="null" /> for defaults. Validated before use.</param>
    /// <param name="options">Projection execution options, or <see langword="null" /> for defaults. Validated before use.</param>
    /// <param name="clock">Clock used to stamp processed-event markers, or <see langword="null" /> for the system clock.</param>
    /// <exception cref="ArgumentNullException"><paramref name="scopeFactory" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException"><c>TableName</c> in <paramref name="storeOptions" /> is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><c>MaxConcurrencyRetries</c> in <paramref name="options" /> is negative.</exception>
    public EfCoreProjectionTransactionRunner(IServiceScopeFactory scopeFactory,
        EntityFrameworkCoreProjectionStoreOptions? storeOptions = null, ProjectionOptions? options = null, TimeProvider? clock = null)
        : this(EfCoreProjectionContextLease<TContext>.FromScopeFactory(scopeFactory), storeOptions, options, clock)
    {
    }

    /// <summary>
    ///     Creates a runner that opens one context per attempt through <paramref name="contextFactory" />.
    /// </summary>
    /// <param name="contextFactory">The delegate that creates one context per projection attempt.</param>
    /// <param name="storeOptions">Projection store options, or <see langword="null" /> for defaults. Validated before use.</param>
    /// <param name="options">Projection execution options, or <see langword="null" /> for defaults. Validated before use.</param>
    /// <param name="clock">Clock used to stamp processed-event markers, or <see langword="null" /> for the system clock.</param>
    /// <exception cref="ArgumentNullException"><paramref name="contextFactory" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException"><c>TableName</c> in <paramref name="storeOptions" /> is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><c>MaxConcurrencyRetries</c> in <paramref name="options" /> is negative.</exception>
    public EfCoreProjectionTransactionRunner(Func<CancellationToken, Task<TContext>> contextFactory,
        EntityFrameworkCoreProjectionStoreOptions? storeOptions = null, ProjectionOptions? options = null, TimeProvider? clock = null)
        : this(EfCoreProjectionContextLease<TContext>.FromDelegate(contextFactory), storeOptions, options, clock)
    {
    }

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
