using System;

namespace LiteBus.Runtime.Abstractions;

/// <summary>
///     One dependency registration: the dependency type, its implementation, instance, or factory,
///     and its lifetime.
/// </summary>
public sealed class DependencyDescriptor : IEquatable<DependencyDescriptor>
{
    /// <summary>
    ///     Creates a transient type registration from <paramref name="dependencyType" /> to
    ///     <paramref name="implementationType" />.
    /// </summary>
    /// <param name="dependencyType">The dependency type to register.</param>
    /// <param name="implementationType">The implementation type registered for the dependency.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dependencyType" /> or <paramref name="implementationType" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="implementationType" /> is not a concrete class assignable to
    ///     <paramref name="dependencyType" />.
    /// </exception>
    public DependencyDescriptor(Type dependencyType, Type implementationType)
        : this(dependencyType, implementationType, InstanceLifetime.Transient)
    {
    }

    /// <summary>
    ///     Creates a type registration from <paramref name="dependencyType" /> to
    ///     <paramref name="implementationType" /> with <paramref name="lifetime" />.
    /// </summary>
    /// <param name="dependencyType">The dependency type to register.</param>
    /// <param name="implementationType">The implementation type registered for the dependency.</param>
    /// <param name="lifetime">The instance lifetime for resolved instances.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dependencyType" /> or <paramref name="implementationType" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="implementationType" /> is not a concrete class assignable to
    ///     <paramref name="dependencyType" />.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="lifetime" /> is not a defined <see cref="InstanceLifetime" /> value.
    /// </exception>
    public DependencyDescriptor(Type dependencyType, Type implementationType, InstanceLifetime lifetime)
        : this(dependencyType, implementationType, lifetime, false, false)
    {
    }

    /// <summary>
    ///     Creates a type registration with explicit collection metadata.
    /// </summary>
    /// <param name="dependencyType">The dependency type to register.</param>
    /// <param name="implementationType">The implementation type registered for the dependency.</param>
    /// <param name="lifetime">The instance lifetime for resolved instances.</param>
    /// <param name="isCollectionRegistration">
    ///     When <see langword="true" />, the descriptor participates in multi-registration collection resolution.
    /// </param>
    /// <param name="isLiteBusDefault">
    ///     When <see langword="true" />, the descriptor registers a LiteBus default implementation for a replaceable port.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dependencyType" /> or <paramref name="implementationType" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="implementationType" /> is not a concrete class assignable to
    ///     <paramref name="dependencyType" />.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="lifetime" /> is not a defined <see cref="InstanceLifetime" /> value.
    /// </exception>
    internal DependencyDescriptor(
        Type dependencyType,
        Type implementationType,
        InstanceLifetime lifetime,
        bool isCollectionRegistration,
        bool isLiteBusDefault)
    {
        ArgumentNullException.ThrowIfNull(dependencyType);
        ArgumentNullException.ThrowIfNull(implementationType);
        ValidateLifetime(lifetime);
        ValidateTypeRegistration(dependencyType, implementationType);

        DependencyType = dependencyType;
        ImplementationType = implementationType;
        Lifetime = lifetime;
        IsCollectionRegistration = isCollectionRegistration;
        IsLiteBusDefault = isLiteBusDefault;
    }

    /// <summary>
    ///     Creates a singleton instance registration of <paramref name="instance" /> as
    ///     <paramref name="dependencyType" />.
    /// </summary>
    /// <param name="dependencyType">The dependency type to register.</param>
    /// <param name="instance">The singleton instance to register.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dependencyType" /> or <paramref name="instance" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="instance" /> is not assignable to <paramref name="dependencyType" />.
    /// </exception>
    public DependencyDescriptor(Type dependencyType, object instance)
        : this(dependencyType, instance, false, false)
    {
    }

    /// <summary>
    ///     Creates a singleton instance registration with explicit collection metadata.
    /// </summary>
    /// <param name="dependencyType">The dependency type to register.</param>
    /// <param name="instance">The singleton instance to register.</param>
    /// <param name="isCollectionRegistration">
    ///     When <see langword="true" />, the descriptor participates in multi-registration collection resolution.
    /// </param>
    /// <param name="isLiteBusDefault">
    ///     When <see langword="true" />, the descriptor registers a LiteBus default implementation for a replaceable port.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dependencyType" /> or <paramref name="instance" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="instance" /> is not assignable to <paramref name="dependencyType" />.
    /// </exception>
    internal DependencyDescriptor(Type dependencyType, object instance, bool isCollectionRegistration, bool isLiteBusDefault)
    {
        ArgumentNullException.ThrowIfNull(dependencyType);
        ArgumentNullException.ThrowIfNull(instance);

        if (!dependencyType.IsInstanceOfType(instance))
        {
            throw new ArgumentException(
                $"Instance type '{instance.GetType().FullName ?? instance.GetType().Name}' is not assignable to " +
                $"service type '{dependencyType.FullName ?? dependencyType.Name}'.",
                nameof(instance));
        }

        DependencyType = dependencyType;
        Instance = instance;
        Lifetime = InstanceLifetime.Singleton;
        IsCollectionRegistration = isCollectionRegistration;
        IsLiteBusDefault = isLiteBusDefault;
    }

    /// <summary>
    ///     Creates a transient factory registration for <paramref name="dependencyType" />.
    /// </summary>
    /// <param name="dependencyType">The dependency type to register.</param>
    /// <param name="factory">The factory function that creates instances of the dependency.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dependencyType" /> or <paramref name="factory" /> is <see langword="null" />.
    /// </exception>
    public DependencyDescriptor(Type dependencyType, Func<IServiceProvider, object> factory)
        : this(dependencyType, factory, InstanceLifetime.Transient)
    {
    }

    /// <summary>
    ///     Creates a factory registration for <paramref name="dependencyType" /> with <paramref name="lifetime" />.
    /// </summary>
    /// <param name="dependencyType">The dependency type to register.</param>
    /// <param name="factory">The factory function that creates instances of the dependency.</param>
    /// <param name="lifetime">The instance lifetime for factory-created instances.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dependencyType" /> or <paramref name="factory" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="lifetime" /> is not a defined <see cref="InstanceLifetime" /> value.
    /// </exception>
    public DependencyDescriptor(
        Type dependencyType,
        Func<IServiceProvider, object> factory,
        InstanceLifetime lifetime)
        : this(dependencyType, factory, lifetime, false, false)
    {
    }

    /// <summary>
    ///     Creates a factory registration with explicit collection metadata.
    /// </summary>
    /// <param name="dependencyType">The dependency type to register.</param>
    /// <param name="factory">The factory function that creates instances of the dependency.</param>
    /// <param name="lifetime">The instance lifetime for factory-created instances.</param>
    /// <param name="isCollectionRegistration">
    ///     When <see langword="true" />, the descriptor participates in multi-registration collection resolution.
    /// </param>
    /// <param name="isLiteBusDefault">
    ///     When <see langword="true" />, the descriptor registers a LiteBus default implementation for a replaceable port.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dependencyType" /> or <paramref name="factory" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="lifetime" /> is not a defined <see cref="InstanceLifetime" /> value.
    /// </exception>
    internal DependencyDescriptor(
        Type dependencyType,
        Func<IServiceProvider, object> factory,
        InstanceLifetime lifetime,
        bool isCollectionRegistration,
        bool isLiteBusDefault)
    {
        ArgumentNullException.ThrowIfNull(dependencyType);
        ArgumentNullException.ThrowIfNull(factory);
        ValidateLifetime(lifetime);

        DependencyType = dependencyType;
        Factory = factory;
        Lifetime = lifetime;
        IsCollectionRegistration = isCollectionRegistration;
        IsLiteBusDefault = isLiteBusDefault;
    }

    /// <summary>
    ///     Dependency type registered with the container.
    /// </summary>
    /// <value>The type used to resolve the dependency from the container.</value>
    public Type DependencyType { get; }

    /// <summary>
    ///     Implementation type created for the dependency.
    /// </summary>
    /// <value>The concrete type that implements <see cref="DependencyType" />, or <see langword="null" /> for instance and factory registrations.</value>
    public Type? ImplementationType { get; }

    /// <summary>
    ///     Pre-created singleton instance registered for the dependency.
    /// </summary>
    /// <value>The instance returned on resolution, or <see langword="null" /> for type and factory registrations.</value>
    public object? Instance { get; }

    /// <summary>
    ///     Factory that creates instances of the dependency.
    /// </summary>
    /// <value>The function that creates resolved instances, or <see langword="null" /> for type and instance registrations.</value>
    public Func<IServiceProvider, object>? Factory { get; }

    /// <summary>
    ///     Lifetime controlling whether resolution reuses one instance or creates a new one.
    /// </summary>
    /// <value>The <see cref="InstanceLifetime" /> that determines how instances are created and managed.</value>
    public InstanceLifetime Lifetime { get; }

    /// <summary>
    ///     True when this descriptor is one entry in a multi-registration collection.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> when the descriptor was created for <see cref="IDependencyRegistry.RegisterCollection" />;
    ///     otherwise, <see langword="false" />.
    /// </value>
    public bool IsCollectionRegistration { get; }

    /// <summary>
    ///     True when this descriptor registers the LiteBus default implementation for a replaceable port.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> when the descriptor was created for a port default; otherwise,
    ///     <see langword="false" />. The composition model reads this flag to list which ports an
    ///     application replaced with an explicit registration.
    /// </value>
    public bool IsLiteBusDefault { get; }

    /// <summary>
    ///     Determines whether <paramref name="other" /> describes the same registration as this descriptor.
    /// </summary>
    /// <param name="other">The descriptor to compare with the current instance.</param>
    /// <returns>
    ///     <see langword="true" /> if the specified descriptor is equal to the current instance; otherwise,
    ///     <see langword="false" />.
    /// </returns>
    /// <remarks>
    ///     Type registrations compare dependency type, implementation type, lifetime, and collection metadata; instance
    ///     and factory registrations compare dependency type, lifetime, collection metadata, and the registered
    ///     instance or factory reference. The LiteBus default port marker records provenance for the composition
    ///     model and does not affect equality, so a default and an explicit registration of the same binding
    ///     are identical under the registration conflict rule.
    /// </remarks>
    public bool Equals(DependencyDescriptor? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;

        if (DependencyType != other.DependencyType)
        {
            return false;
        }

        if (Lifetime != other.Lifetime)
        {
            return false;
        }

        if (IsCollectionRegistration != other.IsCollectionRegistration)
        {
            return false;
        }

        if (ImplementationType is not null || other.ImplementationType is not null)
        {
            return ImplementationType == other.ImplementationType;
        }

        if (Instance is not null || other.Instance is not null)
        {
            return ReferenceEquals(Instance, other.Instance);
        }

        if (Factory is not null || other.Factory is not null)
        {
            return ReferenceEquals(Factory, other.Factory);
        }

        return true;
    }

    /// <summary>
    ///     Creates a collection-registration descriptor for a concrete implementation type.
    /// </summary>
    /// <param name="dependencyType">The service type resolved as <c>IEnumerable&lt;T&gt;</c>.</param>
    /// <param name="implementationType">The implementation type registered for the collection.</param>
    /// <param name="lifetime">The instance lifetime for resolved instances.</param>
    /// <returns>A descriptor marked for collection registration.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dependencyType" /> or <paramref name="implementationType" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="implementationType" /> is not a concrete class assignable to
    ///     <paramref name="dependencyType" />.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="lifetime" /> is not a defined <see cref="InstanceLifetime" /> value.
    /// </exception>
    public static DependencyDescriptor ForCollection(
        Type dependencyType,
        Type implementationType,
        InstanceLifetime lifetime = InstanceLifetime.Transient)
    {
        return new DependencyDescriptor(dependencyType, implementationType, lifetime, true, false);
    }

    /// <summary>
    ///     Creates a collection-registration descriptor for a pre-created singleton instance.
    /// </summary>
    /// <param name="dependencyType">The service type resolved as <c>IEnumerable&lt;T&gt;</c>.</param>
    /// <param name="instance">The singleton instance to register in the collection.</param>
    /// <returns>A descriptor marked for collection registration.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dependencyType" /> or <paramref name="instance" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="instance" /> is not assignable to <paramref name="dependencyType" />.
    /// </exception>
    public static DependencyDescriptor ForCollection(Type dependencyType, object instance)
    {
        return new DependencyDescriptor(dependencyType, instance, true, false);
    }

    /// <summary>
    ///     Creates a collection-registration descriptor for a factory-created instance.
    /// </summary>
    /// <param name="dependencyType">The service type resolved as <c>IEnumerable&lt;T&gt;</c>.</param>
    /// <param name="factory">The factory that creates collection item instances.</param>
    /// <param name="lifetime">The instance lifetime for factory-created instances.</param>
    /// <returns>A descriptor marked for collection registration.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dependencyType" /> or <paramref name="factory" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="lifetime" /> is not a defined <see cref="InstanceLifetime" /> value.
    /// </exception>
    public static DependencyDescriptor ForCollection(
        Type dependencyType,
        Func<IServiceProvider, object> factory,
        InstanceLifetime lifetime = InstanceLifetime.Transient)
    {
        return new DependencyDescriptor(dependencyType, factory, lifetime, true, false);
    }

    /// <summary>
    ///     Creates a LiteBus default port descriptor for a concrete implementation type.
    /// </summary>
    /// <param name="dependencyType">The port type resolved from the mediation scope.</param>
    /// <param name="implementationType">The default implementation type registered for the port.</param>
    /// <param name="lifetime">The instance lifetime for resolved instances.</param>
    /// <returns>A descriptor marked as a LiteBus default port registration.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dependencyType" /> or <paramref name="implementationType" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="implementationType" /> is not a concrete class assignable to
    ///     <paramref name="dependencyType" />.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="lifetime" /> is not a defined <see cref="InstanceLifetime" /> value.
    /// </exception>
    public static DependencyDescriptor ForDefaultPort(
        Type dependencyType,
        Type implementationType,
        InstanceLifetime lifetime = InstanceLifetime.Transient)
    {
        return new DependencyDescriptor(dependencyType, implementationType, lifetime, false, true);
    }

    /// <summary>
    ///     Creates a LiteBus default port descriptor for a pre-created singleton instance.
    /// </summary>
    /// <param name="dependencyType">The port type resolved from the mediation scope.</param>
    /// <param name="instance">The default singleton instance registered for the port.</param>
    /// <returns>A descriptor marked as a LiteBus default port registration.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dependencyType" /> or <paramref name="instance" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="instance" /> is not assignable to <paramref name="dependencyType" />.
    /// </exception>
    public static DependencyDescriptor ForDefaultPort(Type dependencyType, object instance)
    {
        return new DependencyDescriptor(dependencyType, instance, false, true);
    }

    /// <summary>
    ///     Creates a LiteBus default port descriptor for a factory-created instance.
    /// </summary>
    /// <param name="dependencyType">The port type resolved from the mediation scope.</param>
    /// <param name="factory">The factory that creates default port instances.</param>
    /// <param name="lifetime">The instance lifetime for factory-created instances.</param>
    /// <returns>A descriptor marked as a LiteBus default port registration.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dependencyType" /> or <paramref name="factory" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="lifetime" /> is not a defined <see cref="InstanceLifetime" /> value.
    /// </exception>
    public static DependencyDescriptor ForDefaultPort(
        Type dependencyType,
        Func<IServiceProvider, object> factory,
        InstanceLifetime lifetime = InstanceLifetime.Transient)
    {
        return new DependencyDescriptor(dependencyType, factory, lifetime, false, true);
    }

    /// <summary>
    ///     Returns a copy of the current descriptor marked as a LiteBus default port registration.
    /// </summary>
    /// <returns>
    ///     The current instance when it is already marked; otherwise, a new descriptor with the same
    ///     binding and collection metadata marked as a LiteBus default port registration.
    /// </returns>
    public DependencyDescriptor AsLiteBusDefault()
    {
        if (IsLiteBusDefault)
        {
            return this;
        }

        if (ImplementationType is not null)
        {
            return new DependencyDescriptor(
                DependencyType,
                ImplementationType,
                Lifetime,
                IsCollectionRegistration,
                true);
        }

        if (Instance is not null)
        {
            return new DependencyDescriptor(DependencyType, Instance, IsCollectionRegistration, true);
        }

        return new DependencyDescriptor(
            DependencyType,
            Factory!,
            Lifetime,
            IsCollectionRegistration,
            true);
    }

    /// <summary>
    ///     Determines whether the specified object is equal to the current instance.
    /// </summary>
    /// <param name="obj">The object to compare with the current instance.</param>
    /// <returns>
    ///     <see langword="true" /> if the specified object is equal to the current instance; otherwise,
    ///     <see langword="false" />.
    /// </returns>
    public override bool Equals(object? obj)
    {
        return Equals(obj as DependencyDescriptor);
    }

    /// <summary>
    ///     Computes a hash code from the fields that equality compares.
    /// </summary>
    /// <returns>A 32-bit signed integer hash code.</returns>
    public override int GetHashCode()
    {
        if (ImplementationType is not null)
        {
            return HashCode.Combine(DependencyType, ImplementationType, Lifetime, IsCollectionRegistration);
        }

        if (Instance is not null)
        {
            return HashCode.Combine(DependencyType, Instance, Lifetime, IsCollectionRegistration);
        }

        if (Factory is not null)
        {
            return HashCode.Combine(DependencyType, Factory, Lifetime, IsCollectionRegistration);
        }

        return HashCode.Combine(DependencyType, Lifetime, IsCollectionRegistration);
    }

    /// <summary>
    ///     Determines whether two specified instances of <see cref="DependencyDescriptor" /> are equal.
    /// </summary>
    /// <param name="left">The first descriptor to compare.</param>
    /// <param name="right">The second descriptor to compare.</param>
    /// <returns><see langword="true" /> if the descriptors are equal; otherwise, <see langword="false" />.</returns>
    public static bool operator ==(DependencyDescriptor? left, DependencyDescriptor? right)
    {
        return Equals(left, right);
    }

    /// <summary>
    ///     Determines whether two specified instances of <see cref="DependencyDescriptor" /> are not equal.
    /// </summary>
    /// <param name="left">The first descriptor to compare.</param>
    /// <param name="right">The second descriptor to compare.</param>
    /// <returns><see langword="true" /> if the descriptors are not equal; otherwise, <see langword="false" />.</returns>
    public static bool operator !=(DependencyDescriptor? left, DependencyDescriptor? right)
    {
        return !Equals(left, right);
    }

    private static void ValidateLifetime(InstanceLifetime lifetime)
    {
        if (!Enum.IsDefined(lifetime))
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), lifetime, "The instance lifetime is not defined.");
        }
    }

    private static void ValidateTypeRegistration(Type dependencyType, Type implementationType)
    {
        if (!implementationType.IsClass || implementationType.IsAbstract)
        {
            throw new ArgumentException(
                $"Implementation type '{implementationType.FullName ?? implementationType.Name}' must be a concrete class.",
                nameof(implementationType));
        }

        var isCompatible = dependencyType.IsGenericTypeDefinition
            ? IsOpenGenericImplementation(dependencyType, implementationType)
            : dependencyType.IsAssignableFrom(implementationType);

        if (!isCompatible)
        {
            throw new ArgumentException(
                $"Implementation type '{implementationType.FullName ?? implementationType.Name}' is not assignable to " +
                $"service type '{dependencyType.FullName ?? dependencyType.Name}'.",
                nameof(implementationType));
        }
    }

    private static bool IsOpenGenericImplementation(Type dependencyType, Type implementationType)
    {
        if (!implementationType.IsGenericTypeDefinition)
        {
            return false;
        }

        if (dependencyType == implementationType)
        {
            return true;
        }

        foreach (var interfaceType in implementationType.GetInterfaces())
        {
            if (interfaceType.IsGenericType && interfaceType.GetGenericTypeDefinition() == dependencyType)
            {
                return true;
            }
        }

        for (var baseType = implementationType.BaseType; baseType is not null; baseType = baseType.BaseType)
        {
            if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == dependencyType)
            {
                return true;
            }
        }

        return false;
    }
}
