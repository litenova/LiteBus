namespace LiteBus.Storage.Testing;

/// <summary>
///     Disposes provider instances returned by contract test factories when they implement <see cref="IAsyncDisposable" />
///     or <see cref="IDisposable" />.
/// </summary>
internal static class ContractDisposal
{
    /// <summary>
    ///     Disposes <paramref name="instance" /> if it implements <see cref="IAsyncDisposable" /> or <see cref="IDisposable" />.
    /// </summary>
    /// <param name="instance">The instance to dispose, or <see langword="null" />.</param>
    /// <returns>A value task that completes when disposal finishes.</returns>
    internal static async ValueTask DisposeAsync(object? instance)
    {
        if (instance is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            return;
        }

        if (instance is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
