using System;
using System.Collections.Generic;
using LiteBus.Runtime.Abstractions.Diagnostics;

namespace LiteBus.Runtime.Abstractions.Hosting;

/// <summary>
///     Startup tasks, background services, and diagnostic probes registered during module composition.
/// </summary>
public sealed class LiteBusHostManifest
{
    /// <summary>
    ///     Creates a manifest from the registered startup task, background service, and diagnostic check entries.
    /// </summary>
    /// <param name="startupTasks">Startup task implementation types registered by modules.</param>
    /// <param name="backgroundServices">Background service implementation types registered by modules.</param>
    /// <param name="diagnosticChecks">Diagnostic probe descriptors registered by modules.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="startupTasks" />, <paramref name="backgroundServices" />, or
    ///     <paramref name="diagnosticChecks" /> is <see langword="null" />.
    /// </exception>
    public LiteBusHostManifest(
        IReadOnlyList<Type> startupTasks,
        IReadOnlyList<Type> backgroundServices,
        IReadOnlyList<DiagnosticCheckDescriptor> diagnosticChecks)
    {
        ArgumentNullException.ThrowIfNull(startupTasks);
        ArgumentNullException.ThrowIfNull(backgroundServices);
        ArgumentNullException.ThrowIfNull(diagnosticChecks);

        StartupTasks = startupTasks;
        BackgroundServices = backgroundServices;
        DiagnosticChecks = diagnosticChecks;
    }

    /// <summary>
    ///     Startup task implementation types registered by modules.
    /// </summary>
    /// <value>The startup task types executed before background services start.</value>
    public IReadOnlyList<Type> StartupTasks { get; }

    /// <summary>
    ///     Background service implementation types registered by modules.
    /// </summary>
    /// <value>The background service types executed for the lifetime of the host.</value>
    public IReadOnlyList<Type> BackgroundServices { get; }

    /// <summary>
    ///     Diagnostic probe descriptors registered by modules.
    /// </summary>
    /// <value>The probe descriptors applications can resolve from dependency injection.</value>
    public IReadOnlyList<DiagnosticCheckDescriptor> DiagnosticChecks { get; }

    /// <summary>
    ///     Creates a manifest snapshot from module configuration after all modules have been built.
    /// </summary>
    /// <param name="moduleConfiguration">The module configuration that collected host registrations.</param>
    /// <returns>A manifest describing startup tasks, background services, and diagnostic probes.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="moduleConfiguration" /> is <see langword="null" />.
    /// </exception>
    public static LiteBusHostManifest FromConfiguration(IModuleConfiguration moduleConfiguration)
    {
        ArgumentNullException.ThrowIfNull(moduleConfiguration);

        return new LiteBusHostManifest(
            [.. moduleConfiguration.StartupTasks],
            [.. moduleConfiguration.BackgroundServices],
            [.. moduleConfiguration.DiagnosticChecks]);
    }
}
