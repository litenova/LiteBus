using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Runtime.Dependencies;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Runtime.Extensions.Microsoft.DependencyInjection;

/// <summary>
///     Adapter that bridges LiteBus dependency registration with Microsoft DI container,
///     handling duplicate registrations gracefully using descriptor equality.
/// </summary>
internal sealed class MicrosoftDependencyRegistryAdapter : IDependencyRegistry
{
    /// <summary>
    ///     Shared registration policy used to track descriptors and detect conflicts.
    /// </summary>
    private readonly DependencyRegistrationTracker _tracker = new();

    /// <summary>
    ///     The service collection receiving LiteBus dependency registrations.
    /// </summary>
    private readonly IServiceCollection _services;

    /// <summary>
    ///     Tracks the Microsoft DI descriptor this adapter registered for each single-registration service type.
    /// </summary>
    /// <remarks>
    ///     <see cref="Replace(DependencyDescriptor)" /> replaces the tracked descriptor instance for the service
    ///     type, so descriptors the application registered directly on the service collection with the same service
    ///     type stay registered. An entry exists only after this adapter added a descriptor for the service type.
    /// </remarks>
    private readonly Dictionary<Type, ServiceDescriptor> _trackedServiceDescriptors = [];

    /// <summary>
    ///     Initializes a new instance of the <see cref="MicrosoftDependencyRegistryAdapter" /> class.
    /// </summary>
    /// <param name="services">The service collection to register services with.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="services" /> is <see langword="null" />.</exception>
    public MicrosoftDependencyRegistryAdapter(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
    }

    /// <summary>
    ///     Gets the number of unique dependency descriptors that have been registered.
    /// </summary>
    /// <value>The count of tracked dependency descriptors.</value>
    public int Count => _tracker.Count;

    /// <summary>
    ///     Registers a dependency descriptor with the underlying service collection if not already registered.
    /// </summary>
    /// <param name="descriptor">The dependency descriptor to register.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="descriptor" /> is <see langword="null" />.</exception>
    /// <exception cref="ModuleCompositionException">
    ///     Thrown when another module already registered <see cref="DependencyDescriptor.DependencyType" /> with a different
    ///     binding.
    /// </exception>
    /// <remarks>
    ///     Duplicate registrations with equal descriptors are ignored; see
    ///     <see cref="DependencyDescriptor.Equals(DependencyDescriptor?)" />.
    /// </remarks>
    public void Register(DependencyDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        if (descriptor.IsCollectionRegistration)
        {
            throw new ModuleCompositionException(
                $"Service type '{descriptor.DependencyType.FullName ?? descriptor.DependencyType.Name}' was registered with collection metadata. " +
                $"Use {nameof(RegisterCollection)} for multi-registration services such as IEnumerable<T> hooks.");
        }

        RegisterCore(descriptor, true);
    }

    /// <inheritdoc />
    public void Replace(DependencyDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        if (descriptor.IsCollectionRegistration)
        {
            throw new ModuleCompositionException(
                $"Service type '{descriptor.DependencyType.FullName ?? descriptor.DependencyType.Name}' was registered with collection metadata. " +
                $"Use {nameof(RegisterCollection)} for multi-registration services such as IEnumerable<T> hooks.");
        }

        if (!_tracker.TryReplace(descriptor))
        {
            return;
        }

        // Overwrite the conflicting descriptor at its original position so resolution returns the
        // replacement and the service collection keeps deterministic ordering.
        var replacement = ConvertToServiceDescriptor(descriptor);

        if (_trackedServiceDescriptors.TryGetValue(descriptor.DependencyType, out var trackedDescriptor))
        {
            // Replace only the descriptor this adapter registered. Descriptors the application registered
            // directly on the service collection with the same service type, including items of an
            // IEnumerable<T> resolution, stay registered.
            var trackedIndex = -1;

            for (var index = 0; index < _services.Count; index++)
            {
                if (ReferenceEquals(_services[index], trackedDescriptor))
                {
                    trackedIndex = index;
                    break;
                }
            }

            if (trackedIndex >= 0)
            {
                _services[trackedIndex] = replacement;
            }
            else
            {
                _services.Add(replacement);
            }

            _trackedServiceDescriptors[descriptor.DependencyType] = replacement;
            return;
        }

        // No descriptor tracked for this service type, so this adapter is overriding a binding the
        // application registered directly on the service collection. Replace every descriptor with the
        // matching service type at the first matching position.
        int? firstIndex = null;

        for (var index = _services.Count - 1; index >= 0; index--)
        {
            if (_services[index].ServiceType == descriptor.DependencyType)
            {
                firstIndex = index;
                _services.RemoveAt(index);
            }
        }

        if (firstIndex.HasValue)
        {
            _services.Insert(firstIndex.Value, replacement);
        }
        else
        {
            _services.Add(replacement);
        }

        _trackedServiceDescriptors[descriptor.DependencyType] = replacement;
    }

    /// <inheritdoc />
    public void RegisterCollection(DependencyDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        if (!descriptor.IsCollectionRegistration)
        {
            throw new ModuleCompositionException(
                $"Service type '{descriptor.DependencyType.FullName ?? descriptor.DependencyType.Name}' must be created with " +
                $"{nameof(DependencyDescriptor.ForCollection)} before calling {nameof(RegisterCollection)}.");
        }

        RegisterCore(descriptor, false);
    }

    /// <summary>
    ///     Returns an enumerator that iterates through the registered dependency descriptors.
    /// </summary>
    /// <returns>An enumerator for the registered dependency descriptors.</returns>
    public IEnumerator<DependencyDescriptor> GetEnumerator()
    {
        return _tracker.GetEnumerator();
    }

    /// <summary>
    ///     Returns a non-generic enumerator that iterates through the registered dependency descriptors.
    /// </summary>
    /// <returns>A non-generic enumerator for the registered dependency descriptors.</returns>
    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    /// <summary>
    ///     Applies shared registration policy and translates accepted descriptors into Microsoft DI registrations.
    /// </summary>
    /// <param name="descriptor">The dependency descriptor to register.</param>
    /// <param name="enforceSingleRegistration">
    ///     When <see langword="true" />, rejects a second binding for the same
    ///     <see cref="DependencyDescriptor.DependencyType" />.
    /// </param>
    private void RegisterCore(DependencyDescriptor descriptor, bool enforceSingleRegistration)
    {
        if (!_tracker.TryTrack(descriptor, enforceSingleRegistration))
        {
            return;
        }

        if (descriptor.IsLiteBusDefault && _services.Any(service => service.ServiceType == descriptor.DependencyType))
        {
            return;
        }

        var serviceDescriptor = ConvertToServiceDescriptor(descriptor);
        _services.Add(serviceDescriptor);

        if (enforceSingleRegistration)
        {
            _trackedServiceDescriptors[descriptor.DependencyType] = serviceDescriptor;
        }
    }

    /// <summary>
    ///     Converts a LiteBus dependency descriptor to a Microsoft DI service descriptor.
    /// </summary>
    /// <param name="descriptor">The dependency descriptor to convert.</param>
    /// <returns>A Microsoft DI service descriptor.</returns>
    /// <exception cref="ArgumentException">
    ///     Thrown when the descriptor is invalid (missing Instance, Factory, or ImplementationType).
    /// </exception>
    private static ServiceDescriptor ConvertToServiceDescriptor(DependencyDescriptor descriptor)
    {
        var serviceLifetime = ConvertLifetime(descriptor.Lifetime);

        if (descriptor.Instance is not null)
        {
            return new ServiceDescriptor(descriptor.DependencyType, descriptor.Instance);
        }

        if (descriptor.Factory is not null)
        {
            return new ServiceDescriptor(descriptor.DependencyType, descriptor.Factory, serviceLifetime);
        }

        if (descriptor.ImplementationType is not null)
        {
            return new ServiceDescriptor(descriptor.DependencyType, descriptor.ImplementationType, serviceLifetime);
        }

        throw new ArgumentException(
            "Invalid dependency descriptor: must have either Instance, Factory, or ImplementationType.",
            nameof(descriptor));
    }

    /// <summary>
    ///     Converts a LiteBus instance lifetime to a Microsoft DI service lifetime.
    /// </summary>
    /// <param name="lifetime">The LiteBus instance lifetime.</param>
    /// <returns>The corresponding Microsoft DI service lifetime.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Thrown when an unknown instance lifetime is provided.
    /// </exception>
    private static ServiceLifetime ConvertLifetime(InstanceLifetime lifetime)
    {
        return lifetime switch
        {
            InstanceLifetime.Transient => ServiceLifetime.Transient,
            InstanceLifetime.Singleton => ServiceLifetime.Singleton,
            InstanceLifetime.Scoped => ServiceLifetime.Scoped,
            _ => throw new ArgumentOutOfRangeException(nameof(lifetime), lifetime, "Unknown instance lifetime.")
        };
    }
}
