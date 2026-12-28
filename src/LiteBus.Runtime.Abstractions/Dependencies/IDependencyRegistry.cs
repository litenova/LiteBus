using System.Collections.Generic;

namespace LiteBus.Runtime.Abstractions;

/// <summary>
///     Collects <see cref="DependencyDescriptor" /> registrations made during module composition.
/// </summary>
/// <remarks>
///     Modules register through <see cref="Register" />. Use <see cref="Replace" /> to overwrite a binding
///     and <see cref="RegisterCollection" /> for multi-registration collections.
/// </remarks>
/// <example>
///     Register a payment gateway during module composition:
///     <code>
///         registry.Register(new DependencyDescriptor(typeof(IPaymentGateway), typeof(StripePaymentGateway)));
///     </code>
/// </example>
public interface IDependencyRegistry : IReadOnlyCollection<DependencyDescriptor>
{
    /// <summary>
    ///     Adds <paramref name="descriptor" /> to the registry.
    /// </summary>
    /// <param name="descriptor">The descriptor binding a dependency type to its implementation, instance, or factory.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="descriptor" /> is <see langword="null" />.</exception>
    void Register(DependencyDescriptor descriptor);

    /// <summary>
    ///     Replaces any existing binding for the dependency type of <paramref name="descriptor" /> with
    ///     <paramref name="descriptor" />.
    /// </summary>
    /// <param name="descriptor">The descriptor that overwrites the existing binding for its dependency type.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="descriptor" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     An identical repeat is a no-op; a different binding overwrites the existing one. This is the
    ///     deliberate override for the registration conflict rule, used when an application replaces a
    ///     LiteBus default port registration with an explicit implementation. The default implementation
    ///     calls <see cref="Register" />, which is correct for identical repeats. Container adapters
    ///     override this to overwrite a conflicting binding in both the tracker and the container.
    /// </remarks>
    void Replace(DependencyDescriptor descriptor)
    {
        Register(descriptor);
    }

    /// <summary>
    ///     Registers a service implementation as one entry in a multi-registration collection resolved through
    ///     <c>IEnumerable&lt;T&gt;</c> (or equivalent container collection resolution).
    /// </summary>
    /// <param name="descriptor">The descriptor for one item of the multi-registration collection.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="descriptor" /> is <see langword="null" />.</exception>
    void RegisterCollection(DependencyDescriptor descriptor);
}
