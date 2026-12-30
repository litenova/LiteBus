namespace LiteBus.Runtime.Abstractions;

/// <summary>
///     Module that registers dependencies and message handlers during composition.
/// </summary>
/// <example>
///     Register services and handlers from <c>Build</c>:
///     <code>
///         public void Build(IModuleConfiguration configuration)
///         {
///             configuration.DependencyRegistry.Register(
///                 new DependencyDescriptor(typeof(IPaymentGateway), typeof(StripePaymentGateway)));
///         }
///     </code>
/// </example>
public interface IModule
{
    /// <summary>
    ///     Registers this module's dependencies and handlers.
    ///     The registry calls this method during the build phase, after child modules are declared.
    /// </summary>
    /// <param name="configuration">
    ///     Provides dependency registration and the message registry for this module.
    /// </param>
    void Build(IModuleConfiguration configuration);
}
