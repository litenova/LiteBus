using System;
using System.Collections.Generic;
using LiteBus.Runtime.Abstractions.Hosting;
using Microsoft.Extensions.Hosting;

namespace LiteBus.Runtime.Extensions.Microsoft.Hosting;

/// <summary>
///     Validates a LiteBus host composition by resolving its registrations from an already built service provider.
/// </summary>
public static class LiteBusHostValidationExtensions
{
    /// <summary>
    ///     Resolves every LiteBus host registration from the host's root provider without starting or running anything.
    /// </summary>
    /// <param name="services">The root service provider built by the host.</param>
    /// <remarks>
    ///     <para>
    ///         Scope validation comes from the host's own <c>ServiceProviderOptions</c>, which is on by default in the
    ///         Development environment. The method does not build or dispose a provider.
    ///     </para>
    ///     <para>
    ///         It makes no database or broker connection unless a service's constructor does.
    ///     </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="services" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="LiteBusHostValidationException">
    ///     Thrown when a host registration cannot be resolved. Every failure is collected before this exception is
    ///     thrown.
    /// </exception>
    public static void ValidateLiteBusHost(this IServiceProvider services)
    {
        ValidateLiteBusHost(services, options: null);
    }

    /// <summary>
    ///     Validates a LiteBus host composition from the host's root provider without starting or running anything.
    /// </summary>
    /// <param name="services">The root service provider built by the host.</param>
    /// <param name="options">
    ///     The checks to run, or <see langword="null" /> to run every check. Each check is individually switchable.
    /// </param>
    /// <remarks>
    ///     <para>
    ///         Scope validation comes from the host's own <c>ServiceProviderOptions</c>, which is on by default in the
    ///         Development environment. The method does not build or dispose a provider.
    ///     </para>
    ///     <para>
    ///         It makes no database or broker connection unless a service's constructor does. The contract round-trip,
    ///         event-consistency, and domain-event completeness checks read the composition model and the configured
    ///         serializer from the provider and are skipped silently when messaging was not composed.
    ///     </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="services" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="LiteBusHostValidationException">
    ///     Thrown when a check fails. Every failure is collected before this exception is thrown.
    /// </exception>
    public static void ValidateLiteBusHost(this IServiceProvider services, LiteBusHostValidationOptions? options)
    {
        var result = ValidateLiteBusHostWithResult(services, options);

        if (result.Failures.Count > 0)
        {
            throw new LiteBusHostValidationException(result.Failures);
        }
    }

    /// <summary>
    ///     Validates a LiteBus host composition from the host's root provider and answers the outcome without throwing.
    /// </summary>
    /// <param name="services">The root service provider built by the host.</param>
    /// <returns>The validation outcome, with one entry per failure and per skipped round trip.</returns>
    /// <remarks>
    ///     Runs every check. The skipped round trips are only visible on the answered result.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="services" /> is <see langword="null" />.
    /// </exception>
    public static LiteBusHostValidationResult ValidateLiteBusHostWithResult(this IServiceProvider services)
    {
        return ValidateLiteBusHostWithResult(services, options: null);
    }

    /// <summary>
    ///     Validates a LiteBus host composition from the host's root provider and answers the outcome without throwing.
    /// </summary>
    /// <param name="services">The root service provider built by the host.</param>
    /// <param name="options">
    ///     The checks to run, or <see langword="null" /> to run every check. Each check is individually switchable.
    /// </param>
    /// <returns>The validation outcome, with one entry per failure and per skipped round trip.</returns>
    /// <remarks>
    ///     <para>
    ///         Scope validation comes from the host's own <c>ServiceProviderOptions</c>, which is on by default in the
    ///         Development environment. The method does not build or dispose a provider.
    ///     </para>
    ///     <para>
    ///         It makes no database or broker connection unless a service's constructor does. The contract round-trip,
    ///         event-consistency, and domain-event completeness checks read the composition model and the configured
    ///         serializer from the provider and are skipped silently when messaging was not composed.
    ///     </para>
    ///     <para>
    ///         The overload to reach for when missing samples do not fail validation: the skipped round trips are
    ///         only visible on the answered result.
    ///     </para>
    ///     <para>
    ///         A check that throws, for example because resolving the composition model or reading it fails, is
    ///         recorded as one failure naming the check instead of escaping the method, so every remaining check
    ///         still runs. Only a <see langword="null" /> <paramref name="services" /> argument throws.
    ///     </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="services" /> is <see langword="null" />.
    /// </exception>
    public static LiteBusHostValidationResult ValidateLiteBusHostWithResult(
        this IServiceProvider services,
        LiteBusHostValidationOptions? options)
    {
        ArgumentNullException.ThrowIfNull(services);

        options ??= new LiteBusHostValidationOptions();
        List<string> failures = [];
        List<string> skippedRoundTrips = [];

        if (options.ValidateRegistrations)
        {
            RunCheck("host registrations", () => ValidateRegistrations(services, failures), failures);
        }

        if (options.ValidateContractRoundTrips)
        {
            RunCheck(
                "message contract round trip",
                () => MessageContractRoundTripCheck.Validate(services, options, failures, skippedRoundTrips),
                failures);
        }

        if (options.ValidateEventConsistency)
        {
            RunCheck(
                "event consistency",
                () => DurableEventConsistencyCheck.Validate(services, options, failures),
                failures);
        }

        return new LiteBusHostValidationResult(failures, skippedRoundTrips);
    }

#pragma warning disable CA1031 // A validation check records failures of every type so one failure never hides the rest.
    /// <summary>
    ///     Runs one validation check and records a failure when the check itself throws.
    /// </summary>
    /// <param name="description">The description of the check being run.</param>
    /// <param name="check">The check to run.</param>
    /// <param name="failures">The failure messages collected so far.</param>
    /// <remarks>
    ///     A broken composition can throw from inside a check, for example while resolving the composition model
    ///     or reading its sections, which is the state validation exists to diagnose. Recording the failure and
    ///     continuing keeps one broken check from hiding every failure the remaining checks would report.
    /// </remarks>
    private static void RunCheck(string description, Action check, List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(failures);

        try
        {
            check();
        }
        catch (Exception exception)
        {
            failures.Add(FormatFailure(description, exception));
        }
    }
#pragma warning restore CA1031

    /// <summary>
    ///     Resolves every LiteBus host registration from the host's root provider.
    /// </summary>
    /// <param name="services">The root service provider built by the host.</param>
    /// <param name="failures">The failure messages collected so far.</param>
    private static void ValidateRegistrations(IServiceProvider services, List<string> failures)
    {
        var manifestInstance = Resolve(services, failures, "host manifest", typeof(LiteBusHostManifest));
        var manifest = manifestInstance as LiteBusHostManifest;

        if (manifest is not null)
        {
            foreach (var startupTaskType in manifest.StartupTasks)
            {
                Resolve(
                    services,
                    failures,
                    $"startup task '{startupTaskType.FullName ?? startupTaskType.Name}'",
                    startupTaskType);
            }

            foreach (var backgroundServiceType in manifest.BackgroundServices)
            {
                Resolve(
                    services,
                    failures,
                    $"background service '{backgroundServiceType.FullName ?? backgroundServiceType.Name}'",
                    backgroundServiceType);
            }

            foreach (var descriptor in manifest.DiagnosticChecks)
            {
                var implementationType = descriptor.ImplementationType;
                Resolve(
                    services,
                    failures,
                    $"diagnostic check '{implementationType.FullName ?? implementationType.Name}'",
                    implementationType);
            }
        }

        if (Resolve(
                services,
                failures,
                "hosted services",
                typeof(IEnumerable<IHostedService>)) is IEnumerable<IHostedService> hostedServices)
        {
            foreach (var hostedService in hostedServices)
            {
                _ = hostedService;
            }
        }
    }

#pragma warning disable CA1031 // A validation helper records failures of every type so one call reports all problems.
    /// <summary>
    ///     Resolves one service type and records a failure when it is missing or cannot be constructed.
    /// </summary>
    /// <param name="services">The root service provider to resolve from.</param>
    /// <param name="failures">The failure messages collected so far.</param>
    /// <param name="description">The description of the target being resolved.</param>
    /// <param name="serviceType">The service type to resolve.</param>
    /// <returns>The resolved instance, or <see langword="null" /> when resolution failed.</returns>
    private static object? Resolve(
        IServiceProvider services,
        List<string> failures,
        string description,
        Type serviceType)
    {
        try
        {
            var instance = services.GetService(serviceType);
            if (instance is null)
            {
                failures.Add($"{description}: no service of type '{serviceType.FullName ?? serviceType.Name}' is registered.");
            }

            return instance;
        }
        catch (Exception exception)
        {
            failures.Add(FormatFailure(description, exception));
            return null;
        }
    }
#pragma warning restore CA1031

    /// <summary>
    ///     Formats one failure with the target description, the exception type, and the exception message.
    /// </summary>
    /// <param name="description">The description of the target that failed.</param>
    /// <param name="exception">The exception raised while resolving the target.</param>
    /// <returns>The formatted failure message.</returns>
    private static string FormatFailure(string description, Exception exception)
    {
        return $"{description}: {exception.GetType().FullName}: {exception.Message}";
    }
}
