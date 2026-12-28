using System;
using LiteBus.Inbox.Abstractions;

namespace LiteBus.Saga.InboxIntegration;

/// <summary>
///     Registers saga support on an <see cref="InboxModuleBuilder" />.
/// </summary>
public static class InboxModuleBuilderSagaExtensions
{
    /// <summary>
    ///     Enables inbox saga support and registers the saga orchestration processor hook.
    /// </summary>
    /// <param name="builder">The inbox module builder to enable saga support on.</param>
    /// <param name="configure">The callback that registers state mappings and selects one saga store.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="configure" /> is <see langword="null" />.
    /// </exception>
    /// <example>
    ///     <code>
    ///         <![CDATA[
    ///         inbox.EnableSaga(saga => saga
    ///             .MapState<OrderSagaState>("order-saga")
    ///             .UseInMemoryStorage());
    ///         ]]>
    ///     </code>
    /// </example>
    public static InboxModuleBuilder EnableSaga(
        this InboxModuleBuilder builder,
        Action<SagaModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        builder.RegisterSaga(new SagaModule(configure));

        return builder.RegisterSaga(new SagaInboxCommandScopeModule());
    }
}
