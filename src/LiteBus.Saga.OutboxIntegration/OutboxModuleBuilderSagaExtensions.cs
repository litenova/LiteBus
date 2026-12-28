using System;
using LiteBus.Messaging;
using LiteBus.Outbox.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Saga;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.OutboxIntegration;

/// <summary>
///     Registers saga support and the saga wakeup scheduler on an <see cref="OutboxModuleBuilder" />.
/// </summary>
public static class OutboxModuleBuilderSagaExtensions
{
    /// <summary>
    ///     Enables outbox saga support, the saga wakeup scheduler, the scheduled wakeup suppression hook, and the
    ///     outbox contract of <see cref="SagaOrchestratorWakeup" />.
    /// </summary>
    /// <param name="builder">The outbox module builder to enable saga support on.</param>
    /// <param name="configure">The callback that registers state mappings and selects one saga store.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="configure" /> is <see langword="null" />.
    /// </exception>
    /// <example>
    ///     <code>
    ///         <![CDATA[
    ///         outbox.EnableSaga(saga => saga
    ///             .MapState<OrderSagaState>("order-saga")
    ///             .UseInMemoryStorage());
    ///         ]]>
    ///     </code>
    /// </example>
    public static OutboxModuleBuilder EnableSaga(
        this OutboxModuleBuilder builder,
        Action<SagaModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        builder.Contracts.Register<SagaOrchestratorWakeup>(SagaOrchestratorWakeup.ContractName);
        builder.RegisterSaga(new SagaModule(configure));

        return builder.RegisterSaga(new SagaOutboxModule());
    }
}
