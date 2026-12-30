using System;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Outbox.Storage.EntityFrameworkCore;

/// <summary>
///     Configures the Entity Framework Core outbox storage module.
/// </summary>
/// <example>
///     Configure EF Core outbox storage for an application context with transactional enqueue:
///     <code>
///         liteBus.AddOutbox(outbox =&gt; outbox.UseEntityFrameworkCoreStorage(builder =&gt;
///             builder.UseDbContext&lt;OrderingDbContext&gt;().EnableSaveChangesInterceptor()));
///     </code>
/// </example>
public sealed class EfCoreOutboxStorageModuleBuilder
{
    /// <summary>
    ///     Application database context type that implements <see cref="IOutboxDbContext" />.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> until <see cref="UseDbContext{TContext}" /> is called. The module fails to build
    ///     when no context type was configured.
    /// </value>
    public Type? DbContextType { get; private set; }

    /// <summary>
    ///     Entity Framework Core store options applied by the outbox store.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="EntityFrameworkCoreOutboxStoreOptions" /> instance. Replace it through
    ///     <see cref="UseOptions" />.
    /// </value>
    public EntityFrameworkCoreOutboxStoreOptions Options { get; private set; } = new();

    /// <summary>
    ///     <see langword="true" /> when <see cref="EnableSaveChangesInterceptor" /> was called, so the module
    ///     registers <see cref="LiteBusOutboxSaveChangesInterceptor" /> in dependency injection during <c>Build</c>.
    /// </summary>
    public bool RegisterSaveChangesInterceptor { get; private set; }

    /// <summary>
    ///     <see langword="true" /> when <see cref="HarvestDomainEvents" /> was called, so the module registers
    ///     <see cref="DomainEvents.EfCoreDomainEventHarvester{TContext}" /> in dependency injection during
    ///     <c>Build</c>.
    /// </summary>
    public bool RegisterDomainEventHarvester { get; private set; }

    /// <summary>
    ///     <see langword="true" /> when <see cref="EnforceTransactionalSetup" /> was called, so the module fails to
    ///     build when the save-changes interceptor is not enabled.
    /// </summary>
    public bool RequireTransactionalSetup { get; private set; }

    /// <summary>
    ///     Requires <see cref="EnableSaveChangesInterceptor" /> before the module builds.
    /// </summary>
    /// <returns>The current builder.</returns>
    public EfCoreOutboxStorageModuleBuilder EnforceTransactionalSetup()
    {
        RequireTransactionalSetup = true;
        return this;
    }

    /// <summary>
    ///     Registers <see cref="LiteBusOutboxSaveChangesInterceptor" /> as a singleton for use with application
    ///     <see cref="DbContext" /> configuration.
    /// </summary>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     The interceptor is not attached to a <see cref="DbContext" /> automatically. Call
    ///     <see
    ///         cref="OutboxDbContextExtensions.AddLiteBusOutboxInterceptor(DbContextOptionsBuilder, LiteBusOutboxSaveChangesInterceptor)" />
    ///     when building context options, for example
    ///     <c>options.AddLiteBusOutboxInterceptor(interceptor)</c>.
    /// </remarks>
    public EfCoreOutboxStorageModuleBuilder EnableSaveChangesInterceptor()
    {
        RegisterSaveChangesInterceptor = true;
        return this;
    }

    /// <summary>
    ///     Registers the harvester that reads the change tracker of the configured database context before collected events stage.
    /// </summary>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     The staging completion handler runs the harvester before it drains the collector, so domain events buffered
    ///     on tracked entities stage with the same <c>SaveChanges</c> call. Aggregates configured through
    ///     <see cref="LiteBus.Outbox.Abstractions.OutboxModuleBuilder" /> harvest through their accessors, and entities
    ///     implementing <see cref="LiteBus.Messaging.Abstractions.IHasDomainEvents" /> harvest by default.
    /// </remarks>
    public EfCoreOutboxStorageModuleBuilder HarvestDomainEvents()
    {
        RegisterDomainEventHarvester = true;
        return this;
    }

    /// <summary>
    ///     Configures the application database context type used by the outbox store.
    /// </summary>
    /// <typeparam name="TContext">
    ///     The application database context type that implements <see cref="IOutboxDbContext" />.
    /// </typeparam>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     Register <see cref="IDbContextFactory{TContext}" /> with the application container. The outbox store creates and
    ///     disposes one context per operation through that factory.
    /// </remarks>
    public EfCoreOutboxStorageModuleBuilder UseDbContext<TContext>()
        where TContext : DbContext, IOutboxDbContext
    {
        DbContextType = typeof(TContext);
        return this;
    }

    /// <summary>
    ///     Replaces the Entity Framework Core store options.
    /// </summary>
    /// <param name="options">The store options that replace the current options.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public EfCoreOutboxStorageModuleBuilder UseOptions(EntityFrameworkCoreOutboxStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        Options = options;
        return this;
    }
}
