using System;
using System.Threading;

namespace LiteBus.Commands.Batching;

/// <summary>
///     Tracks, per asynchronous flow, whether a command batch is running, so a batch started from inside another
///     batch is refused.
/// </summary>
/// <remarks>
///     Each batch commits on its own. A batch started from a handler that runs inside another batch would commit
///     independently of the outer one and silently break its atomicity, so the batch mediator refuses it with an
///     <see cref="InvalidOperationException" />.
/// </remarks>
internal static class CommandBatchNesting
{
    private static readonly AsyncLocal<string?> ActiveBatchId = new();

    public static bool IsRunning => ActiveBatchId.Value is not null;

    public static string? CurrentBatchId => ActiveBatchId.Value;

    /// <summary>
    ///     Marks a batch as running in the current asynchronous flow until the returned scope is disposed.
    /// </summary>
    /// <param name="batchId">
    ///     The identifier of the batch entering execution, or <see langword="null" /> to generate one.
    /// </param>
    /// <returns>The scope that clears the marker.</returns>
    /// <exception cref="InvalidOperationException">A batch is already running in the current asynchronous flow.</exception>
    public static IDisposable Enter(string? batchId = null)
    {
        if (ActiveBatchId.Value is not null)
        {
            throw new InvalidOperationException(
                "A command batch cannot start inside another command batch: each batch commits on its own, so a nested "
                + "batch would commit independently of the batch that contains it. Send the commands as part of the "
                + "outer batch instead.");
        }

        ActiveBatchId.Value = string.IsNullOrWhiteSpace(batchId) ? Guid.NewGuid().ToString() : batchId;
        return new Scope();
    }

    private sealed class Scope : IDisposable
    {
        private bool _disposed;

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ActiveBatchId.Value = null;
        }
    }
}
