using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Messaging.Holds;

/// <summary>
///     Acquires the declared pipeline holds for a message before its main handler reads anything.
/// </summary>
/// <typeparam name="TMessage">The type of message this pre-handler acquires holds for.</typeparam>
/// <remarks>
///     <para>
///         The declaration comes from the message's <see cref="HoldDeclaration" />, read through
///         <see cref="IMessageMetadataAccessor" /> for the runtime message type, so one open generic registration
///         covers every message. A message declaring no holds, declaring none explicitly, recording a
///         <see cref="DeclarationExemptions" /> exemption for holds, or computing an empty key list acquires
///         nothing and reaches its handler unchanged.
///     </para>
///     <para>
///         Keys are ordered canonically by <see cref="HoldKeyOrdering" /> before acquisition, so two commands sharing
///         keys acquire them in the same order and can never deadlock waiting on each other. The acquired lease is
///         stored in the ambient execution context, where the hold release completion handler disposes it after the
///         unit of work finished.
///     </para>
///     <para>
///         Runs at <see cref="HandlerPriorities.HoldAcquire" />, after validation, authorization, idempotency, audit
///         setup, and timestamp stamping, and before the command handler reads anything. A timeout raises
///         <see cref="HoldConflictException" />, which the registered refusal classifier ends as a conflict refusal
///         carrying the declaration's conflict code; it never surfaces as an unhandled timeout.
///     </para>
/// </remarks>
[HandlerPriority(HandlerPriorities.HoldAcquire)]
public sealed class HoldPreHandler<TMessage> : IMessagePreHandler<TMessage>
    where TMessage : notnull
{
    /// <summary>
    ///     Reads the hold declaration for the message being mediated.
    /// </summary>
    private readonly IMessageMetadataAccessor _metadataAccessor;

    /// <summary>
    ///     The dispatch scope the acquisition resolves the hold provider from.
    /// </summary>
    private readonly IServiceProvider _services;

    /// <summary>
    ///     Initializes a new instance of the <see cref="HoldPreHandler{TMessage}" /> class.
    /// </summary>
    /// <param name="metadataAccessor">Reads the hold declaration for the message being mediated.</param>
    /// <param name="services">The dispatch scope the acquisition resolves the hold provider from.</param>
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
