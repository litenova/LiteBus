using System;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Runtime.Composition;

/// <summary>
///     Default implementation of <see cref="ILiteBusBuilder" /> used by host adapters.
/// </summary>
/// <example>
///     Create the builder host adapters pass to application modules:
///     <code>
///         var builder = new LiteBusBuilder(moduleRegistry);
///         builder.AddApplicationModule(new OrderApplicationModule());
///     </code>
/// </example>
public sealed class LiteBusBuilder : ILiteBusBuilder
{
    /// <summary>
    ///     Creates a builder that exposes <paramref name="modules" />.
    /// </summary>
    /// <param name="modules">The module registry exposed to configuration callbacks.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="modules" /> is <see langword="null" />.
    /// </exception>
    public LiteBusBuilder(IModuleRegistry modules)
    {
        ArgumentNullException.ThrowIfNull(modules);

        Modules = modules;
    }

    /// <inheritdoc />
    public IModuleRegistry Modules { get; }
}
