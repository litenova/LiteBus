using System;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Inbox.Storage.EntityFrameworkCore;

/// <summary>
///     Registers <see cref="LiteBusInboxSaveChangesInterceptor" /> on <see cref="DbContext" /> options builders so
///     queued inbox envelopes flush during <c>SaveChanges</c>.
/// </summary>
public static class InboxDbContextExtensions
{
    /// <summary>
    ///     Registers <see cref="LiteBusInboxSaveChangesInterceptor" /> on the current options builder.
    /// </summary>
    /// <param name="optionsBuilder">Options builder being configured.</param>
    /// <param name="interceptor">Interceptor that flushes queued inbox envelopes during <c>SaveChanges</c>.</param>
    /// <returns>The same options builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="optionsBuilder" /> or <paramref name="interceptor" /> is <see langword="null" />.</exception>
    /// <example>
    ///     Attach the interceptor when configuring context options:
    ///     <code>
    ///         optionsBuilder.AddLiteBusInboxInterceptor(interceptor);
    ///     </code>
    /// </example>
    public static DbContextOptionsBuilder AddLiteBusInboxInterceptor(
        this DbContextOptionsBuilder optionsBuilder,
        LiteBusInboxSaveChangesInterceptor interceptor)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        ArgumentNullException.ThrowIfNull(interceptor);

        optionsBuilder.AddInterceptors(interceptor);
        return optionsBuilder;
    }

    /// <summary>
    ///     Registers <see cref="LiteBusInboxSaveChangesInterceptor" /> on the current typed options builder.
    /// </summary>
    /// <typeparam name="TContext">The context type being configured.</typeparam>
    /// <param name="optionsBuilder">Typed options builder being configured.</param>
    /// <param name="interceptor">Interceptor that flushes queued inbox envelopes during <c>SaveChanges</c>.</param>
    /// <returns>The same options builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="optionsBuilder" /> or <paramref name="interceptor" /> is <see langword="null" />.</exception>
    /// <example>
    ///     Attach the interceptor when configuring typed context options:
    ///     <code>
    ///         optionsBuilder.AddLiteBusInboxInterceptor(interceptor);
    ///     </code>
    /// </example>
    public static DbContextOptionsBuilder<TContext> AddLiteBusInboxInterceptor<TContext>(
        this DbContextOptionsBuilder<TContext> optionsBuilder,
        LiteBusInboxSaveChangesInterceptor interceptor)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        ArgumentNullException.ThrowIfNull(interceptor);

        optionsBuilder.AddInterceptors(interceptor);
        return optionsBuilder;
    }
}
