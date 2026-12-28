using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Messaging.Holds;

/// <summary>
///     Acquires the declared pipeline holds for a message before its main handler reads anything.
/// </summary>
/// <typeparam name="TMessage">The message type this pre-handler acquires holds for.</typeparam>
/// <remarks>
///     Reads the <see cref="HoldDeclaration" /> through <see cref="IMessageMetadataAccessor" /> for the runtime
///     message type, so one open generic registration covers every message. A message declaring no holds, recording
///     a <see cref="DeclarationExemptions" /> exemption for holds, or computing an empty key list acquires nothing.
///     Keys order canonically by <see cref="HoldKeyOrdering" /> before acquisition. The lease is stored in the ambient
///     execution context for the release completion handler. Runs at <see cref="HandlerPriorities.HoldAcquire" />,
///     after validation, authorization, idempotency, audit setup, and timestamp stamping. A timeout raises
///     <see cref="HoldConflictException" />, which ends the mediation as a conflict refusal carrying the declaration
///     conflict code.
/// </remarks>
[HandlerPriority(HandlerPriorities.HoldAcquire)]
public sealed class HoldPreHandler<TMessage> : IMessagePreHandler<TMessage>
    where TMessage : notnull
{
    private readonly IMessageMetadataAccessor _metadataAccessor;

    private readonly IServiceProvider _services;

    /// <summary>
    ///     Creates a pre-handler reading hold declarations and resolving the hold provider from the dispatch scope.
    /// </summary>
    /// <param name="metadataAccessor">Reads the hold declaration for the message being mediated.</param>
    /// <param name="services">Dispatch scope the acquisition resolves the hold provider from.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="metadataAccessor" /> or <paramref name="services" /> is <see langword="null" />.
    /// </exception>
    public HoldPreHandler(IMessageMetadataAccessor metadataAccessor, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(metadataAccessor);
        ArgumentNullException.ThrowIfNull(services);

        _metadataAccessor = metadataAccessor;
        _services = services;
    }

    /// <inheritdoc />
    public async Task PreHandleAsync(TMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var messageType = message.GetType();

        if (!_metadataAccessor.TryGet<HoldDeclaration>(messageType, out var declaration) || declaration.IsNone)
        {
            return;
        }

        if (_metadataAccessor.TryGet<DeclarationExemptions>(messageType, out var exemptions)
            && exemptions.Covers<HoldDeclaration>())
        {
            return;
        }

        var orderedKeys = HoldKeyOrdering.Order(declaration.KeysSelector(message));

        if (orderedKeys.Count == 0)
        {
            return;
        }

        if (_services.GetService(typeof(IHoldProvider)) is not IHoldProvider provider)
        {
            throw new MessageFaultException(
                messageType,
                "holds.provider.missing",
                $"The message '{messageType.Name}' declares pipeline holds, but no '{nameof(IHoldProvider)}' is registered. Register one with 'UseHolds' or an application provider.");
        }

        var lease = await provider
            .AcquireAsync(
                new HoldAcquireRequest(orderedKeys, declaration.Patience, declaration.ConflictRefusalCode),
                cancellationToken)
            .ConfigureAwait(false);

        AmbientExecutionContext.Current.Data.Set(new HoldLease(lease.DisposeAsync));
    }
}
