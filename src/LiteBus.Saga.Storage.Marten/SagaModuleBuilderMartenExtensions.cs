using System;
using LiteBus.Saga;

namespace LiteBus.Saga.Storage.Marten;

/// <summary>
///     Adds Marten saga storage selection to <see cref="SagaModuleBuilder" />.
/// </summary>
public static class SagaModuleBuilderMartenExtensions
{
    /// <summary>
    ///     Selects Marten saga storage for the current saga composition.
    /// </summary>
    /// <param name="builder">Saga module builder that receives the storage registration.</param>
    /// <param name="configure">
    ///     Callback that configures the Marten saga store options, or <see langword="null" /> for the defaults.
    /// </param>
    /// <returns>The current builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     <para>
    ///         The store resolves the application-owned <c>IDocumentStore</c> and the messaging
    ///         <c>TimeProvider</c>, and is registered as a singleton <c>ISagaStore</c>. The application
    ///         registers Marten itself with <c>AddMarten</c>; LiteBus does not register Marten.
    ///     </para>
    /// </remarks>
    /// <example>
    ///     Select Marten saga storage during composition:
    ///     <code>
    ///         sagas.UseMarten();
    ///     </code>
    /// </example>
    public static SagaModuleBuilder UseMarten(
        this SagaModuleBuilder builder,
        Action<MartenSagaStoreOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new MartenSagaStoreOptions();
        configure?.Invoke(options);

        return builder.RegisterStorage(new MartenSagaModule(options));
    }
}
