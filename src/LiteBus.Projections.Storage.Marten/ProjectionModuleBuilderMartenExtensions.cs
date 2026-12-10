using System;
using LiteBus.Projections;

namespace LiteBus.Projections.Storage.Marten;

/// <summary>
///     Provides Marten storage extensions for <see cref="ProjectionModuleBuilder" />.
/// </summary>
public static class ProjectionModuleBuilderMartenExtensions
{
    /// <summary>
    ///     Selects Marten read-model storage for the current projection composition.
    /// </summary>
    /// <param name="builder">The projection module builder.</param>
    /// <param name="configure">The Marten projection storage configuration callback.</param>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     <para>
    ///         The runner resolves the application-owned <c>IDocumentStore</c> and the messaging
    ///         <c>IMessageSerializer</c>, <c>ProjectionOptions</c>, and <c>TimeProvider</c>, and is registered as
    ///         a singleton <c>IProjectionTransactionRunner</c>. The application registers Marten itself with
    ///         <c>AddMarten</c>; LiteBus does not register Marten.
    ///     </para>
    /// </remarks>
    public static ProjectionModuleBuilder UseMartenProjections(
        this ProjectionModuleBuilder builder,
        Action<MartenProjectionStoreOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new MartenProjectionStoreOptions();
        configure?.Invoke(options);

        return builder.RegisterStorage(new MartenProjectionStorageModule(options));
    }
}
