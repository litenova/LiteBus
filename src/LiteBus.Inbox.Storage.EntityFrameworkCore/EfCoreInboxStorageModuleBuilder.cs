using System;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Inbox.Storage.EntityFrameworkCore;

/// <summary>
///     Configures the Entity Framework Core inbox storage module.
/// </summary>
/// <example>
///     Configure the inbox store with an application database context and transactional acceptance:
///     <code>
///         builder.UseDbContext&lt;MyDbContext&gt;()
///             .EnableSaveChangesInterceptor()
///             .EnforceTransactionalSetup();
///     </code>
/// </example>
public sealed class EfCoreInboxStorageModuleBuilder
{
    /// <summary>
    ///     Database context type that implements <see cref="IInboxDbContext" />; <see langword="null" /> until
    ///     <c>UseDbContext</c> is called.
    /// </summary>
    public Type? DbContextType { get; private set; }

    /// <summary>
    ///     Entity Framework Core inbox store options.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="EntityFrameworkCoreInboxStoreOptions" /> instance.
    /// </value>
    public EntityFrameworkCoreInboxStoreOptions Options { get; private set; } = new();

    /// <summary>
    ///     Gets a value indicating whether <see cref="LiteBusInboxSaveChangesInterceptor" /> is registered in dependency
    ///     injection.
    /// </summary>
    public bool RegisterSaveChangesInterceptor { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether <see cref="EnforceTransactionalSetup" /> was called and Build() must fail when the
    ///     save-changes interceptor is not enabled.
    /// </summary>
    public bool RequireTransactionalSetup { get; private set; }

    /// <summary>
    ///     Requires <see cref="EnableSaveChangesInterceptor" /> to be called before the module builds; otherwise the
    ///     module build throws <c>DurableStorageConfigurationException</c>.
    /// </summary>
    /// <returns>The current builder.</returns>
    public EfCoreInboxStorageModuleBuilder EnforceTransactionalSetup()
    {
        RequireTransactionalSetup = true;
        return this;
    }

    /// <summary>
    ///     Registers <see cref="LiteBusInboxSaveChangesInterceptor" /> as a singleton for use with application
    ///     <see cref="DbContext" /> configuration.
    /// </summary>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     The interceptor is not attached to a <see cref="DbContext" /> automatically. Attach it with
    ///     <see
    ///         cref="InboxDbContextExtensions.AddLiteBusInboxInterceptor(DbContextOptionsBuilder, LiteBusInboxSaveChangesInterceptor)" />
    ///     when building context options.
    /// </remarks>
    public EfCoreInboxStorageModuleBuilder EnableSaveChangesInterceptor()
    {
        RegisterSaveChangesInterceptor = true;
        return this;
    }

    /// <summary>
    ///     Configures the application database context type used by the inbox store.
    /// </summary>
    /// <typeparam name="TContext">The database context type.</typeparam>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     Register <see cref="IDbContextFactory{TContext}" /> with the application container. The inbox store creates and
    ///     disposes one context per operation through that factory.
    /// </remarks>
    public EfCoreInboxStorageModuleBuilder UseDbContext<TContext>()
        where TContext : DbContext, IInboxDbContext
    {
        DbContextType = typeof(TContext);
        return this;
    }

    /// <summary>
    ///     Replaces the Entity Framework Core store options.
    /// </summary>
    /// <param name="options">Store options that replace the current options instance.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public EfCoreInboxStorageModuleBuilder UseOptions(EntityFrameworkCoreInboxStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        return this;
    }
}
