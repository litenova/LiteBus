using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Applies one projection attempt inside its own database transaction or, for the non-relational provider, a single save.
/// </summary>
internal static class EfCoreProjectionAttemptExecutor
{
    /// <summary>
    ///     Routes one projection attempt to the transactional or the in-memory execution for its provider.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="clock">The clock used to stamp the processed-event marker.</param>
    /// <param name="provider">The resolved storage provider for this attempt.</param>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="applyAsync">The callback that stages the read-model writes for this attempt.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the attempt commits or proves to be a redelivery.</returns>
    internal static Task ExecuteAsync<TContext>(
        TContext dbContext,
        TimeProvider clock,
        EfCoreStorageProvider provider,
        string projectionName,
        string eventId,
        Func<TContext, CancellationToken, Task> applyAsync,
        CancellationToken cancellationToken)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(applyAsync);

        return provider == EfCoreStorageProvider.InMemory
            ? ExecuteWithoutTransactionAsync(dbContext, clock, projectionName, eventId, applyAsync, cancellationToken)
            : ExecuteTransactionalAsync(dbContext, clock, projectionName, eventId, applyAsync, cancellationToken);
    }

    /// <summary>
    ///     Applies one projection attempt inside its own database transaction.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="clock">The clock used to stamp the processed-event marker.</param>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="applyAsync">The callback that stages the read-model writes for this attempt.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the attempt commits or proves to be a redelivery.</returns>
    internal static async Task ExecuteTransactionalAsync<TContext>(
        TContext dbContext,
        TimeProvider clock,
        string projectionName,
        string eventId,
        Func<TContext, CancellationToken, Task> applyAsync,
        CancellationToken cancellationToken)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(applyAsync);

        using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (await EfCoreProjectionClaimStore.IsAlreadyClaimedAsync(dbContext, projectionName, eventId, cancellationToken).ConfigureAwait(false))
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return;
            }

            EfCoreProjectionClaimStore.Claim(dbContext, projectionName, eventId, clock);
            await applyAsync(dbContext, cancellationToken).ConfigureAwait(false);

            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
        catch (DbUpdateException)
        {
            // A concurrent runner may have committed the same marker between the claim check and the save.
            // The transaction is rolled back first so the verification query runs outside an aborted transaction.
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);

            if (await EfCoreProjectionClaimStore.IsAlreadyClaimedAsync(dbContext, projectionName, eventId, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            throw;
        }
    }

    /// <summary>
    ///     Applies one projection attempt without an explicit transaction for the non-relational in-memory provider.
    /// </summary>
    /// <typeparam name="TContext">The application database context type.</typeparam>
    /// <param name="dbContext">The database context for this attempt.</param>
    /// <param name="clock">The clock used to stamp the processed-event marker.</param>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="applyAsync">The callback that stages the read-model writes for this attempt.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the attempt saves or proves to be a redelivery.</returns>
    /// <remarks>
    ///     The in-memory provider supports no transactions, so the claim and the writes save in one call without
    ///     atomicity. Relational providers always run through the transactional attempt instead.
    /// </remarks>
    internal static async Task ExecuteWithoutTransactionAsync<TContext>(
        TContext dbContext,
        TimeProvider clock,
        string projectionName,
        string eventId,
        Func<TContext, CancellationToken, Task> applyAsync,
        CancellationToken cancellationToken)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(applyAsync);

        if (await EfCoreProjectionClaimStore.IsAlreadyClaimedAsync(dbContext, projectionName, eventId, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        EfCoreProjectionClaimStore.Claim(dbContext, projectionName, eventId, clock);
        await applyAsync(dbContext, cancellationToken).ConfigureAwait(false);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            if (await EfCoreProjectionClaimStore.IsAlreadyClaimedAsync(dbContext, projectionName, eventId, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            throw;
        }
    }
}
