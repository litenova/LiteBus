using System;

namespace LiteBus.Commands.Recurring;

/// <summary>
///     Carries the host options of one recurring command batch, registered once per source type.
/// </summary>
/// <typeparam name="TSource">The source that produces the commands of each pass.</typeparam>
/// <remarks>
///     <see cref="CommandModuleBuilderRecurringExtensions.AddRecurringBatch{TSource}(CommandModuleBuilder, System.Action{RecurringCommandHostOptions})" /> registers one declaration per
///     source as a singleton instance, and <see cref="RecurringCommandBatchBackgroundService{TSource}" /> takes it
///     through its constructor. Keying the options by the source type lets several recurring batches keep their own
///     options, and the host can construct the background service from its constructor alone.
/// </remarks>
public sealed class RecurringCommandBatchDeclaration<TSource>
    where TSource : class, IRecurringCommandBatchSource
{
    /// <summary>
    ///     Stores the host options keyed by batch source type.
    /// </summary>
    /// <param name="hostOptions">The lifecycle and timing settings of the loop.</param>
    /// <exception cref="ArgumentNullException"><paramref name="hostOptions" /> is <see langword="null" />.</exception>
    public RecurringCommandBatchDeclaration(RecurringCommandHostOptions hostOptions)
    {
        ArgumentNullException.ThrowIfNull(hostOptions);
        HostOptions = hostOptions;
    }

    /// <summary>
    ///     Lifecycle and timing settings of the loop.
    /// </summary>
    /// <value>The host options supplied for this source at registration.</value>
    public RecurringCommandHostOptions HostOptions { get; }
}
