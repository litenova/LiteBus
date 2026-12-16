using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox;
using LiteBus.Outbox;
using LiteBus.Outbox.Abstractions;
using LiteBus.Runtime.Abstractions.Hosting;
using LiteBus.Runtime.Extensions.Microsoft.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LiteBus.Testing;

/// <summary>
///     Starts and stops LiteBus manifest-hosted services in integration tests.
/// </summary>
public static class LiteBusHostedServiceExtensions
{
    /// <summary>
    ///     Starts every <see cref="IHostedService" /> registered by <c>AddLiteBus</c>.
    /// </summary>
    /// <param name="provider">The service provider built with LiteBus modules.</param>
    /// <param name="cancellationToken">A token that cancels host startup.</param>
    /// <returns>A task that completes after each hosted service has started.</returns>
    public static async Task StartLiteBusHostedServicesAsync(
        IServiceProvider provider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);

        foreach (var hostedService in provider.GetServices<IHostedService>())
        {
            await hostedService.StartAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Stops every <see cref="IHostedService" /> in reverse registration order.
    /// </summary>
    /// <param name="provider">The service provider built with LiteBus modules.</param>
    /// <param name="cancellationToken">A token that cancels host shutdown.</param>
    /// <returns>A task that completes after each hosted service has stopped.</returns>
    public static async Task StopLiteBusHostedServicesAsync(
        IServiceProvider provider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);

        var hostedServices = provider.GetServices<IHostedService>().ToList();

        for (var index = hostedServices.Count - 1; index >= 0; index--)
        {
            await hostedServices[index].StopAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Removes every LiteBus hosted service registration from the collection so manifest startup tasks and
    ///     background services never start.
    /// </summary>
    /// <param name="services">The service collection holding the LiteBus composition.</param>
    /// <returns>The same service collection, for chaining.</returns>
    /// <remarks>
    ///     <para>
    ///         Call this after <c>AddLiteBus</c> and before the provider or host is built. Hosted services the
    ///         application registered itself stay registered; only registrations that belong to LiteBus assemblies
    ///         are removed. The single LiteBus orchestrator registration runs every manifest startup task and
    ///         background service, so removing it disables both.
    ///     </para>
    ///     <para>
    ///         In <c>WebApplicationFactory</c> tests, call this from the service configuration callback before the
    ///         host builds, then drive outbox processing explicitly instead of polling over HTTP.
    ///     </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="services" /> is <see langword="null" />.
    /// </exception>
    public static IServiceCollection DisableLiteBusBackgroundServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        for (var index = services.Count - 1; index >= 0; index--)
        {
            if (IsLiteBusHostedService(services[index]))
            {
                services.RemoveAt(index);
            }
        }

        return services;
    }

    /// <summary>
    ///     Resolves the generic-host adapter for <see cref="InboxProcessorBackgroundService" />.
    /// </summary>
    /// <param name="provider">The service provider built with an enabled inbox processor.</param>
    /// <returns>The <see cref="IHostedService" /> that runs the inbox processor loop.</returns>
    public static IHostedService GetInboxProcessorHostedService(IServiceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        return provider.GetHostedServiceForBackgroundService<InboxProcessorBackgroundService>();
    }

    /// <summary>
    ///     Resolves the generic-host adapter for <see cref="OutboxProcessorBackgroundService" />.
    /// </summary>
    /// <param name="provider">The service provider built with an enabled outbox processor.</param>
    /// <returns>The <see cref="IHostedService" /> that runs the outbox processor loop.</returns>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="provider" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    ///     Thrown when no adapter was registered for <see cref="OutboxProcessorBackgroundService" />, because the
    ///     outbox processor is not enabled in the composition.
    /// </exception>
    public static IHostedService GetOutboxProcessorHostedService(IServiceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        return provider.GetHostedServiceForBackgroundService<OutboxProcessorBackgroundService>();
    }

    /// <summary>
    ///     Verifies that manifest background service registrations match the expected implementation types.
    /// </summary>
    /// <param name="provider">The service provider built with LiteBus modules.</param>
    /// <param name="expectedBackgroundServices">The expected background service implementation types.</param>
    /// <returns>The resolved <see cref="LiteBusHostManifest" /> for further assertions.</returns>
    public static LiteBusHostManifest AssertBackgroundServices(
        IServiceProvider provider,
        params Type[] expectedBackgroundServices)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(expectedBackgroundServices);

        var manifest = provider.GetRequiredService<LiteBusHostManifest>();

        if (!manifest.BackgroundServices.OrderBy(type => type.FullName, StringComparer.Ordinal)
                .SequenceEqual(expectedBackgroundServices.OrderBy(type => type.FullName, StringComparer.Ordinal)))
        {
            var expected = string.Join(", ", expectedBackgroundServices.Select(type => type.FullName));
            var actual = string.Join(", ", manifest.BackgroundServices.Select(type => type.FullName));
            throw new InvalidOperationException(
                $"LiteBus background services do not match. Expected: [{expected}]. Actual: [{actual}].");
        }

        return manifest;
    }

    /// <summary>
    ///     Waits until the outbox is idle: no background immediate dispatch is in flight and no pending, publishing,
    ///     or failed message is waiting to be processed.
    /// </summary>
    /// <param name="provider">The service provider built with an enabled outbox module.</param>
    /// <param name="timeout">
    ///     The maximum time to wait. <see cref="Timeout.InfiniteTimeSpan" /> waits until the outbox is idle or
    ///     <paramref name="cancellationToken" /> is cancelled.
    /// </param>
    /// <param name="ignoreFutureVisible">
    ///     When <see langword="true" /> (the default), messages whose visibility time is still in the future count as
    ///     idle. When <see langword="false" />, they block the wait until they become visible and are processed.
    /// </param>
    /// <param name="cancellationToken">A token that cancels waiting without stopping the processor loop.</param>
    /// <returns>A task that completes when the outbox is idle.</returns>
    /// <remarks>
    ///     <para>
    ///         Background immediate dispatches tracked through <see cref="IOutboxImmediateDispatchMonitor" /> settle
    ///         first. Each waiting round then reads the stored pending, publishing, and failed rows through
    ///         <see cref="IOutboxManager" />. When the processor loop is running, the wait wakes as soon as the next
    ///         pass completes through
    ///         <see cref="OutboxProcessorControl.WaitForNextPassAsync(long, CancellationToken)" />; when no loop is
    ///         running (for example after
    ///         <see cref="DisableLiteBusBackgroundServices(IServiceCollection)" />), the wait polls the store on a
    ///         short slice so passes driven explicitly by the test are observed too.
    ///     </para>
    ///     <para>
    ///         This is the deterministic settle hook for <c>WebApplicationFactory</c> hosts: start the LiteBus hosted
    ///         services, exercise the application, then await this method instead of polling with fixed delays.
    ///     </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="provider" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Thrown when <paramref name="timeout" /> is negative and is not
    ///     <see cref="Timeout.InfiniteTimeSpan" />.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    ///     Thrown when the provider has no <see cref="IOutboxManager" /> to read outbox state from.
    /// </exception>
    /// <exception cref="TimeoutException">
    ///     Thrown when the outbox is still not idle after <paramref name="timeout" /> elapses.
    /// </exception>
    public static async Task WaitForOutboxIdleAsync(
        IServiceProvider provider,
        TimeSpan timeout,
        bool ignoreFutureVisible = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);

        if (timeout != Timeout.InfiniteTimeSpan)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(timeout, TimeSpan.Zero);
        }

        var manager = provider.GetService(typeof(IOutboxManager)) as IOutboxManager
            ?? throw new InvalidOperationException(
                "WaitForOutboxIdleAsync requires an outbox manager in the provider. Register the outbox module so IOutboxManager is available.");

        var monitor = provider.GetService(typeof(IOutboxImmediateDispatchMonitor)) as IOutboxImmediateDispatchMonitor;
        var control = provider.GetService(typeof(OutboxProcessorControl)) as OutboxProcessorControl;
        var clock = provider.GetService(typeof(TimeProvider)) as TimeProvider ?? TimeProvider.System;

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        if (timeout != Timeout.InfiniteTimeSpan)
        {
            timeoutSource.CancelAfter(timeout);
        }

        var waitToken = timeoutSource.Token;
        var blockingCount = 0;

        try
        {
            while (true)
            {
                if (monitor is not null)
                {
                    await monitor.WaitForInFlightAsync(waitToken).ConfigureAwait(false);
                }

                var afterPassCount = control?.CompletedPassCount ?? 0;
                blockingCount = await CountBlockingMessagesAsync(
                    manager, ignoreFutureVisible, clock.GetUtcNow(), waitToken).ConfigureAwait(false);

                if (blockingCount == 0)
                {
                    return;
                }

                await WaitForPassOrPollAsync(control, afterPassCount, waitToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"The outbox did not become idle within {timeout}. {blockingCount} blocking message(s) remain.",
                exception);
        }
    }

    /// <summary>
    ///     The longest slice the idle wait blocks on one pass notification before re-reading the store.
    /// </summary>
    private static readonly TimeSpan PollSliceInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>
    ///     Counts pending, publishing, and failed rows that block idleness at the given instant.
    /// </summary>
    /// <param name="manager">The outbox manager used to read stored rows.</param>
    /// <param name="ignoreFutureVisible">Whether future-visible waiting rows count as idle.</param>
    /// <param name="now">The instant used to decide whether a row is visible yet.</param>
    /// <param name="cancellationToken">A token that cancels the query.</param>
    /// <returns>The number of rows that block idleness.</returns>
    private static async Task<int> CountBlockingMessagesAsync(
        IOutboxManager manager,
        bool ignoreFutureVisible,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var filter = new OutboxMessageFilter
        {
            Statuses = [OutboxStatus.Pending, OutboxStatus.Publishing, OutboxStatus.Failed]
        };

        var blockingCount = 0;
        string? cursor = null;

        while (true)
        {
            var page = await manager.QueryAsync(
                filter,
                new OutboxMessagePageRequest { PageSize = 200, Cursor = cursor },
                cancellationToken).ConfigureAwait(false);

            foreach (var row in page.Items)
            {
                if (IsBlocking(row, ignoreFutureVisible, now))
                {
                    blockingCount++;
                }
            }

            if (!page.HasMore)
            {
                return blockingCount;
            }

            if (page.NextCursor is null || string.Equals(page.NextCursor, cursor, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Outbox query reported more pages but returned a cursor that does not advance. "
                    + "The registered store query implementation is not honoring keyset pagination.");
            }

            cursor = page.NextCursor;
        }
    }

    /// <summary>
    ///     Determines whether one stored row blocks idleness.
    /// </summary>
    /// <param name="row">The stored outbox row.</param>
    /// <param name="ignoreFutureVisible">Whether future-visible waiting rows count as idle.</param>
    /// <param name="now">The instant used to decide whether the row is visible yet.</param>
    /// <returns>
    ///     <see langword="true" /> when the row blocks idleness; otherwise <see langword="false" />.
    /// </returns>
    private static bool IsBlocking(OutboxEnvelope row, bool ignoreFutureVisible, DateTimeOffset now)
    {
        if (row.Status == OutboxStatus.Publishing)
        {
            return true;
        }

        return row.VisibleAfter is null || row.VisibleAfter.Value <= now || !ignoreFutureVisible;
    }

    /// <summary>
    ///     Waits for the next processor pass, or polls once when no processor loop is running.
    /// </summary>
    /// <param name="control">
    ///     The processor control, or <see langword="null" /> when no processor loop is registered.
    /// </param>
    /// <param name="afterPassCount">The completed pass count observed before the store check.</param>
    /// <param name="cancellationToken">A token that cancels waiting.</param>
    /// <returns>A task that completes when a pass completed or the poll slice elapsed.</returns>
    private static async Task WaitForPassOrPollAsync(
        OutboxProcessorControl? control,
        long afterPassCount,
        CancellationToken cancellationToken)
    {
        if (control is null)
        {
            await Task.Delay(PollSliceInterval, cancellationToken).ConfigureAwait(false);
            return;
        }

        using var sliceSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        sliceSource.CancelAfter(PollSliceInterval);

        try
        {
            await control.WaitForNextPassAsync(afterPassCount, sliceSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (sliceSource.IsCancellationRequested
            && !cancellationToken.IsCancellationRequested)
        {
            // The slice elapsed without a completed pass; the caller re-reads the store.
        }
    }

    /// <summary>
    ///     Determines whether one service descriptor is a LiteBus <see cref="IHostedService" /> registration.
    /// </summary>
    /// <param name="descriptor">The descriptor to inspect.</param>
    /// <returns>
    ///     <see langword="true" /> when the descriptor belongs to a LiteBus assembly; otherwise
    ///     <see langword="false" />.
    /// </returns>
    private static bool IsLiteBusHostedService(ServiceDescriptor descriptor)
    {
        if (descriptor.ServiceType != typeof(IHostedService))
        {
            return false;
        }

        return IsLiteBusType(descriptor.ImplementationType)
            || IsLiteBusType(descriptor.ImplementationInstance?.GetType())
            || IsLiteBusType(descriptor.ImplementationFactory?.Target?.GetType());
    }

    /// <summary>
    ///     Determines whether a type belongs to a LiteBus assembly.
    /// </summary>
    /// <param name="type">The type to inspect, or <see langword="null" />.</param>
    /// <returns>
    ///     <see langword="true" /> when the type assembly name is <c>LiteBus</c> or starts with <c>LiteBus.</c>
    ///     without naming a test assembly; otherwise <see langword="false" />.
    /// </returns>
    /// <remarks>
    ///     The assembly name decides, never the type namespace, so an application or test hosted service that uses
    ///     a <c>LiteBus.*</c> namespace without shipping in a LiteBus assembly is kept. Test assemblies
    ///     (<c>.UnitTests</c>, <c>.IntegrationTests</c>, and <c>.Tests</c> suffixes) are excluded for the same reason.
    /// </remarks>
    private static bool IsLiteBusType(Type? type)
    {
        if (type is null)
        {
            return false;
        }

        var assemblyName = type.Assembly.GetName().Name;

        if (string.IsNullOrEmpty(assemblyName))
        {
            return false;
        }

        var isLiteBusAssembly = string.Equals(assemblyName, "LiteBus", StringComparison.Ordinal)
            || assemblyName.StartsWith("LiteBus.", StringComparison.Ordinal);

        if (!isLiteBusAssembly)
        {
            return false;
        }

        return !assemblyName.EndsWith(".UnitTests", StringComparison.Ordinal)
            && !assemblyName.EndsWith(".IntegrationTests", StringComparison.Ordinal)
            && !assemblyName.EndsWith(".Tests", StringComparison.Ordinal);
    }
}
