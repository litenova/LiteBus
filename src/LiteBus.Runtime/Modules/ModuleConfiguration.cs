using System;
using System.Collections.Generic;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Runtime.Modules;

/// <summary>
///     Default implementation of <see cref="IModuleConfiguration" /> that provides dependency registry access
///     and context management for sharing objects between modules.
/// </summary>
internal sealed class ModuleConfiguration : IModuleConfiguration
{
    private readonly List<Type> _backgroundServices = [];

    private readonly HashSet<Type> _backgroundServiceTypes = [];

    private readonly List<Action> _compositionValidations = [];

    private readonly Dictionary<Type, object> _contexts = [];

    private readonly List<DiagnosticCheckDescriptor> _diagnosticChecks = [];

    private readonly Dictionary<Type, string> _diagnosticCheckNamesByType = [];

    private readonly Dictionary<string, Type> _diagnosticCheckTypesByName = new(StringComparer.Ordinal);

    private readonly List<Type> _startupTasks = [];

    private readonly HashSet<Type> _startupTaskTypes = [];

    public ModuleConfiguration(IDependencyRegistry dependencyRegistry)
    {
        ArgumentNullException.ThrowIfNull(dependencyRegistry);

        DependencyRegistry = dependencyRegistry;
    }

    /// <inheritdoc />
    public IDependencyRegistry DependencyRegistry { get; }

    /// <inheritdoc />
    public IReadOnlyList<Type> StartupTasks => [.. _startupTasks];

    /// <inheritdoc />
    public IReadOnlyList<Type> BackgroundServices => [.. _backgroundServices];

    /// <inheritdoc />
    public IReadOnlyList<DiagnosticCheckDescriptor> DiagnosticChecks => [.. _diagnosticChecks];

    /// <inheritdoc />
    public IReadOnlyList<Action> CompositionValidations => [.. _compositionValidations];

    /// <inheritdoc />
    public void RegisterCompositionValidation(Action validate)
    {
        ArgumentNullException.ThrowIfNull(validate);
        _compositionValidations.Add(validate);
    }

    /// <inheritdoc />
    public void RegisterStartupTask(Type implementationType)
    {
        ArgumentNullException.ThrowIfNull(implementationType);

        if (typeof(IBackgroundService).IsAssignableFrom(implementationType))
        {
            throw new ArgumentException(
                $"Type '{implementationType.FullName ?? implementationType.Name}' implements {nameof(IBackgroundService)}. " +
                $"Use {nameof(RegisterBackgroundService)} instead of {nameof(RegisterStartupTask)}.",
                nameof(implementationType));
        }

        ValidateHostImplementationType(implementationType, typeof(IStartupTask));

        if (_startupTaskTypes.Add(implementationType))
        {
            _startupTasks.Add(implementationType);
        }
    }

    /// <inheritdoc />
    public void RegisterBackgroundService(Type implementationType)
    {
        ArgumentNullException.ThrowIfNull(implementationType);

        if (typeof(IStartupTask).IsAssignableFrom(implementationType))
        {
            throw new ArgumentException(
                $"Type '{implementationType.FullName ?? implementationType.Name}' implements {nameof(IStartupTask)}. " +
                $"Use {nameof(RegisterStartupTask)} instead of {nameof(RegisterBackgroundService)}.",
                nameof(implementationType));
        }

        ValidateHostImplementationType(implementationType, typeof(IBackgroundService));

        if (_backgroundServiceTypes.Add(implementationType))
        {
            _backgroundServices.Add(implementationType);
        }
    }

    /// <inheritdoc />
    public void RegisterDiagnosticCheck(Type implementationType, string name)
    {
        ArgumentNullException.ThrowIfNull(implementationType);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        ValidateHostImplementationType(implementationType, typeof(IDiagnosticCheck));

        if (_diagnosticCheckNamesByType.TryGetValue(implementationType, out var registeredName))
        {
            if (string.Equals(registeredName, name, StringComparison.Ordinal))
            {
                return;
            }

            throw new ModuleCompositionException(
                $"Diagnostic check type '{implementationType.FullName ?? implementationType.Name}' is already registered " +
                $"as '{registeredName}' and cannot also be registered as '{name}'.");
        }

        if (_diagnosticCheckTypesByName.TryGetValue(name, out var registeredType))
        {
            throw new ModuleCompositionException(
                $"Diagnostic check name '{name}' is already registered by type " +
                $"'{registeredType.FullName ?? registeredType.Name}' and cannot also be registered by type " +
                $"'{implementationType.FullName ?? implementationType.Name}'.");
        }

        _diagnosticCheckNamesByType.Add(implementationType, name);
        _diagnosticCheckTypesByName.Add(name, implementationType);
        _diagnosticChecks.Add(new DiagnosticCheckDescriptor(implementationType, name));
    }

    /// <inheritdoc />
    public T GetContext<T>() where T : class
    {
        if (_contexts.TryGetValue(typeof(T), out var context))
        {
            return (T) context;
        }

        throw new ModuleCompositionException(
            $"Context of type '{typeof(T).Name}' was not found. " +
            "Ensure the module that provides this context has been registered and runs before this module.");
    }

    /// <inheritdoc />
    public void SetContext<T>(T context) where T : class
    {
        ArgumentNullException.ThrowIfNull(context);

        var contextType = typeof(T);

        if (_contexts.TryGetValue(contextType, out var existingContext))
        {
            if (ReferenceEquals(existingContext, context))
            {
                return;
            }

            throw new ModuleCompositionException(
                $"Context of type '{contextType.FullName ?? contextType.Name}' is already registered. " +
                "Each shared module context must have a single owner.");
        }

        _contexts.Add(contextType, context);
    }

    /// <inheritdoc />
    public bool TryGetContext<T>(out T? context) where T : class
    {
        if (_contexts.TryGetValue(typeof(T), out var contextObj))
        {
            context = (T) contextObj;
            return true;
        }

        context = null;
        return false;
    }

    /// <inheritdoc />
    public T GetOrCreateContext<T>(Func<T> factory) where T : class
    {
        ArgumentNullException.ThrowIfNull(factory);

        var contextType = typeof(T);

        // Return existing context if found.
        if (_contexts.TryGetValue(contextType, out var existingContext))
        {
            return (T) existingContext;
        }

        var newContext = factory();

        if (newContext is null)
        {
            throw new ModuleCompositionException(
                $"The context factory for '{contextType.FullName ?? contextType.Name}' returned null.");
        }

        _contexts.Add(contextType, newContext);
        return newContext;
    }

    private static void ValidateHostImplementationType(Type implementationType, Type contractType)
    {
        if (!contractType.IsAssignableFrom(implementationType))
        {
            throw new ArgumentException(
                $"Type '{implementationType.FullName ?? implementationType.Name}' must implement {contractType.Name}.",
                nameof(implementationType));
        }

        if (!implementationType.IsClass || implementationType.IsAbstract)
        {
            throw new ArgumentException(
                $"Type '{implementationType.FullName ?? implementationType.Name}' must be a concrete class.",
                nameof(implementationType));
        }
    }
}
