using System;
using LiteBus.Outbox.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Outbox.Storage.EntityFrameworkCore;

/// <summary>
///     Registers Entity Framework Core outbox storage through <see cref="OutboxModuleBuilder" />.
/// </summary>
public static class OutboxModuleBuilderEfCoreExtensions
{
    /// <summary>
    ///     Registers the EF Core outbox store as an outbox child module.
    /// </summary>
    /// <param name="builder">The outbox module builder.</param>
    /// <param name="configure">The EF Core store configuration action.</param>
    /// <returns>The outbox module builder for chaining.</returns>
    public static OutboxModuleBuilder UseEntityFrameworkCoreStorage(
        this OutboxModuleBuilder builder,
        Action<EfCoreOutboxStorageModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        return builder.RegisterStorage(new EfCoreOutboxStorageModule(configure));
    }

    /// <summary>
    ///     Registers the EF Core outbox store for the application database context and harvests its tracked
    ///     domain events into the outbox.
    /// </summary>
    /// <typeparam name="TContext">The application database context type bound to the current scope.</typeparam>
    /// <param name="builder">The outbox module builder.</param>
    /// <returns>The outbox module builder for chaining.</returns>
    /// <remarks>
    ///     <para>
    ///         Call this method instead of <c>UseEntityFrameworkCoreStorage</c> when the outbox should collect
    ///         domain events from tracked aggregates: it configures
    ///         <typeparamref name="TContext" /> as the outbox context, enables the save-changes interceptor, and
    ///         registers <see cref="DomainEvents.EfCoreDomainEventHarvester{TContext}" />. Aggregates implementing
    ///         <see cref="LiteBus.Messaging.Abstractions.IHasDomainEvents" /> harvest by default; configure additional
    ///         shapes with <c>outbox.HarvestDomainEvents</c>.
    ///     </para>
    ///     <para>
    ///         Register <see cref="Microsoft.EntityFrameworkCore.IDbContextFactory{TContext}" /> with the application
    ///         container. The outbox store creates and disposes one context per operation through that factory.
    ///     </para>
    /// </remarks>
    public static OutboxModuleBuilder HarvestEfCoreDomainEvents<TContext>(this OutboxModuleBuilder builder)
        where TContext : DbContext, IOutboxDbContext
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.RegisterStorage(new EfCoreOutboxStorageModule(storage =>
        {
            storage.UseDbContext<TContext>();
            storage.EnableSaveChangesInterceptor();
            storage.HarvestDomainEvents();
        }));
    }
}
