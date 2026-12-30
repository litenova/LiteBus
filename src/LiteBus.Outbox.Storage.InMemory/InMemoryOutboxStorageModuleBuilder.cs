using System;

namespace LiteBus.Outbox.Storage.InMemory;

/// <summary>
///     Configures the in-memory outbox store module.
/// </summary>
/// <example>
///     Limit store capacity and supply a clock for a test:
///     <code>
///         builder.UseOptions(new InMemoryOutboxStoreOptions { Capacity = 1000 });
///         builder.UseTimeProvider(TimeProvider.System);
///     </code>
/// </example>
public sealed class InMemoryOutboxStorageModuleBuilder
{
    /// <summary>
    ///     In-memory store options applied when the module builds.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="InMemoryOutboxStoreOptions" /> instance.
    /// </value>
    public InMemoryOutboxStoreOptions Options { get; private set; } = new();

    /// <summary>
    ///     Time provider registered with the dependency container when set.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default. When set, the module registers it and the store reads it
    ///     for lease expiry; when <see langword="null" />, the module uses <see cref="TimeProvider.System" />
    ///     without registering it.
    /// </value>
    public TimeProvider? TimeProvider { get; private set; }

    /// <summary>
    ///     Replaces the in-memory store options.
    /// </summary>
    /// <param name="options">Options that replace the current store options.</param>
    /// <returns>The current builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public InMemoryOutboxStorageModuleBuilder UseOptions(InMemoryOutboxStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        Options = options;
        return this;
    }

    /// <summary>
    ///     Supplies the time provider used for lease expiry when a lease request omits an explicit clock value.
    /// </summary>
    /// <param name="timeProvider">Time provider registered with the container and used by the store.</param>
    /// <returns>The current builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="timeProvider" /> is <see langword="null" />.</exception>
    public InMemoryOutboxStorageModuleBuilder UseTimeProvider(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        TimeProvider = timeProvider;
        return this;
    }
}
