namespace LiteBus.Runtime.Abstractions;

/// <summary>
///     Exposes the module registry that feature packages extend with registration methods.
/// </summary>
/// <remarks>
///     Feature packages add registration methods as extensions on this interface. The runtime package
///     references no messaging, durable messaging, storage, or transport package, so extensions live
///     in feature packages.
/// </remarks>
/// <example>
///     Register a module during host composition:
///     <code>
///         builder.Modules.Register(new OrderModule());
///     </code>
/// </example>
public interface ILiteBusBuilder
{
    /// <summary>
    ///     Module registry used by feature-specific composition extensions.
    /// </summary>
    /// <value>The registry that collects modules before graph validation and build.</value>
    IModuleRegistry Modules { get; }
}
