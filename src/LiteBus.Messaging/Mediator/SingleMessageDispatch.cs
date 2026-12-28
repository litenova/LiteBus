using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.MediationStrategies;

namespace LiteBus.Messaging.Mediator;

/// <summary>
///     Dispatches high-level single-handler message mediation calls on behalf of <see cref="MessageMediator" />.
/// </summary>
/// <remarks>
///     Caches the runtime result-contract scan and closed generic delegate per message type so untyped
///     <see cref="IMessageMediator.MediateAsync(object, MessageMediationSettings?, CancellationToken)" /> and
///     <see cref="IMessageMediator.TryMediateAsync(object, MessageMediationSettings?, CancellationToken)" /> calls
///     route result-bearing messages through their typed pipeline without repeating reflection on every call.
/// </remarks>
internal static class SingleMessageDispatch
{
    /// <summary>
    ///     Caches the untyped mediate path per message runtime type.
    /// </summary>
    private static readonly ConcurrentDictionary<Type, Func<MessageMediator, object, MessageMediationSettings, CancellationToken, Task>> MediateDispatchers = new();

    /// <summary>
    ///     Caches the untyped try-mediate path per message runtime type.
    /// </summary>
    private static readonly ConcurrentDictionary<Type, Func<MessageMediator, object, MessageMediationSettings, CancellationToken, Task<MediationResult>>> TryMediateDispatchers = new();

    /// <summary>
    ///     The open generic helper closed over each result-bearing message's declared result type for the untyped
    ///     mediate path.
    /// </summary>
    private static readonly MethodInfo MediateResultBearingMethod =
        typeof(SingleMessageDispatch).GetMethod(nameof(MediateResultBearingAsync), BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException($"Could not resolve {nameof(MediateResultBearingAsync)}.");

    /// <summary>
    ///     The open generic helper closed over each result-bearing message's declared result type for the untyped
    ///     try-mediate path.
    /// </summary>
    private static readonly MethodInfo TryMediateResultBearingMethod =
        typeof(SingleMessageDispatch).GetMethod(nameof(TryMediateResultBearingAsync), BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException($"Could not resolve {nameof(TryMediateResultBearingAsync)}.");

    /// <summary>
    ///     Mediates an untyped message through a single registered handler.
    /// </summary>
    /// <param name="mediator">The core message mediator.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="settings">Optional settings controlling the mediation.</param>
    /// <param name="cancellationToken">Cancellation token for the mediation.</param>
    /// <returns>A task representing the asynchronous mediation operation.</returns>
    public static Task MediateAsync(
        MessageMediator mediator,
        object message,
        MessageMediationSettings? settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mediator);
        ArgumentNullException.ThrowIfNull(message);

        settings ??= new MessageMediationSettings();

        var dispatcher = MediateDispatchers.GetOrAdd(message.GetType(), CreateMediateDispatcher);

        return dispatcher(mediator, message, settings, cancellationToken);
    }

    /// <summary>
    ///     Mediates a result-producing message through a single registered handler and returns its result.
    /// </summary>
    /// <typeparam name="TMessageResult">The type of result produced by the message.</typeparam>
    /// <param name="mediator">The core message mediator.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="settings">Optional settings controlling the mediation.</param>
    /// <param name="cancellationToken">Cancellation token for the mediation.</param>
    /// <returns>A task containing the result produced by the handler.</returns>
    public static Task<TMessageResult> MediateAsync<TMessageResult>(
        MessageMediator mediator,
        IProducesResult<TMessageResult> message,
        MessageMediationSettings? settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mediator);
        ArgumentNullException.ThrowIfNull(message);

        settings ??= new MessageMediationSettings();

        var request = new MessageMediationRequest<IProducesResult<TMessageResult>, Task<TMessageResult>>
        {
            MessageResolveStrategy = new ActualTypeOrFirstAssignableTypeMessageResolveStrategy(),
            MessageMediationStrategy = new SingleAsyncHandlerMediationStrategy<IProducesResult<TMessageResult>, TMessageResult>(),
            Tags = settings.Routing.Tags,
            Items = settings.Items,
            Identity = settings.Identity,
            Cause = settings.Cause,
            HandlerPredicate = settings.Routing.HandlerPredicate
        };

        return mediator.Mediate(message, request, cancellationToken);
    }

    /// <summary>
    ///     Mediates an untyped message through a single registered handler and captures refusal endings as values.
    /// </summary>
    /// <param name="mediator">The core message mediator.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="settings">Optional settings controlling the mediation.</param>
    /// <param name="cancellationToken">Cancellation token for the mediation.</param>
    /// <returns>The outcome, and the reason and code when a decision stopped the pipeline.</returns>
    public static Task<MediationResult> TryMediateAsync(
        MessageMediator mediator,
        object message,
        MessageMediationSettings? settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mediator);
        ArgumentNullException.ThrowIfNull(message);

        settings ??= new MessageMediationSettings();

        var dispatcher = TryMediateDispatchers.GetOrAdd(message.GetType(), CreateTryMediateDispatcher);

        return dispatcher(mediator, message, settings, cancellationToken);
    }

    /// <summary>
    ///     Mediates a result-producing message through a single registered handler and captures refusal endings as
    ///     values.
    /// </summary>
    /// <typeparam name="TMessageResult">The type of result produced by the message.</typeparam>
    /// <param name="mediator">The core message mediator.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="settings">Optional settings controlling the mediation.</param>
    /// <param name="cancellationToken">Cancellation token for the mediation.</param>
    /// <returns>The outcome and value, or the reason and code when a decision stopped the pipeline.</returns>
    public static async Task<MediationResult<TMessageResult>> TryMediateAsync<TMessageResult>(
        MessageMediator mediator,
        IProducesResult<TMessageResult> message,
        MessageMediationSettings? settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mediator);
        ArgumentNullException.ThrowIfNull(message);

        settings ??= new MessageMediationSettings();
        var capture = new MediationEndingCapture();

        var request = new MessageMediationRequest<IProducesResult<TMessageResult>, Task<TMessageResult>>
        {
            MessageResolveStrategy = new ActualTypeOrFirstAssignableTypeMessageResolveStrategy(),
            MessageMediationStrategy = new SingleAsyncHandlerMediationStrategy<IProducesResult<TMessageResult>, TMessageResult>(),
            Tags = settings.Routing.Tags,
            Items = WithEndingCapture(settings.Items, capture),
            Identity = settings.Identity,
            Cause = settings.Cause,
            HandlerPredicate = settings.Routing.HandlerPredicate
        };

        try
        {
            var value = await mediator.Mediate(message, request, cancellationToken).ConfigureAwait(false);

            return MediationResultFactory.FromCapture(capture, value, hasValue: true);
        }
        catch (Exception exception) when (MediationExceptionFilters.IsRefusal(exception))
        {
            EscapedRefusal.Record(capture, exception);
            return MediationResultFactory.FromCapture<TMessageResult>(capture, value: default, hasValue: false);
        }
    }

    /// <summary>
    ///     Streams results for a streaming message through a single registered stream handler.
    /// </summary>
    /// <typeparam name="TMessageResult">The type of elements produced by the stream.</typeparam>
    /// <param name="mediator">The core message mediator.</param>
    /// <param name="message">The streaming message to mediate.</param>
    /// <param name="settings">Optional settings controlling the mediation.</param>
    /// <param name="cancellationToken">Cancellation token for stream enumeration.</param>
    /// <returns>An async enumerable yielding the elements produced by the stream handler.</returns>
    public static IAsyncEnumerable<TMessageResult> StreamAsync<TMessageResult>(
        MessageMediator mediator,
        IStreamMessage<TMessageResult> message,
        MessageMediationSettings? settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mediator);
        ArgumentNullException.ThrowIfNull(message);

        settings ??= new MessageMediationSettings();

        var request = new MessageMediationRequest<IStreamMessage<TMessageResult>, IAsyncEnumerable<TMessageResult>>
        {
            MessageResolveStrategy = new ActualTypeOrFirstAssignableTypeMessageResolveStrategy(),
            MessageMediationStrategy = new SingleStreamHandlerMediationStrategy<IStreamMessage<TMessageResult>, TMessageResult>(cancellationToken),
            Tags = settings.Routing.Tags,
            Items = settings.Items,
            Identity = settings.Identity,
            Cause = settings.Cause,
            HandlerPredicate = settings.Routing.HandlerPredicate
        };

        return mediator.Mediate(message, request, cancellationToken);
    }

    /// <summary>
    ///     Evaluates guards and validators for a message without invoking its main handler.
    /// </summary>
    /// <param name="mediator">The core message mediator.</param>
    /// <param name="message">The message to evaluate.</param>
    /// <param name="settings">Optional settings controlling the evaluation.</param>
    /// <param name="cancellationToken">Cancellation token for the evaluation.</param>
    /// <returns>The decision reached by the guard and validator stages.</returns>
    public static Task<MediationDecision> EvaluateAsync(
        MessageMediator mediator,
        object message,
        MessageMediationSettings? settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mediator);
        ArgumentNullException.ThrowIfNull(message);

        settings ??= new MessageMediationSettings();

        var request = new MessageMediationRequest<object, Task<MediationDecision>>
        {
            MessageResolveStrategy = new ActualTypeOrFirstAssignableTypeMessageResolveStrategy(),
            MessageMediationStrategy = new DecisionEvaluationMediationStrategy<object>(),
            Tags = settings.Routing.Tags,
            Items = settings.Items,
            Identity = settings.Identity,
            Cause = settings.Cause,
            HandlerPredicate = settings.Routing.HandlerPredicate
        };

        return mediator.Mediate(message, request, cancellationToken);
    }

    /// <summary>
    ///     Mediates a message that declares no single result type through the void strategy.
    /// </summary>
    /// <param name="mediator">The core message mediator.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="settings">The settings controlling the mediation.</param>
    /// <param name="cancellationToken">Cancellation token for the mediation.</param>
    /// <returns>A task representing the asynchronous mediation operation.</returns>
    private static Task MediateWithoutResultAsync(
        MessageMediator mediator,
        object message,
        MessageMediationSettings settings,
        CancellationToken cancellationToken)
    {
        var request = new MessageMediationRequest<object, Task>
        {
            MessageResolveStrategy = new ActualTypeOrFirstAssignableTypeMessageResolveStrategy(),
            MessageMediationStrategy = new SingleAsyncHandlerMediationStrategy<object>(),
            Tags = settings.Routing.Tags,
            Items = settings.Items,
            Identity = settings.Identity,
            Cause = settings.Cause,
            HandlerPredicate = settings.Routing.HandlerPredicate
        };

        return mediator.Mediate(message, request, cancellationToken);
    }

    /// <summary>
    ///     Mediates a result-bearing message through the generic overload and discards the typed result for the caller.
    /// </summary>
    /// <typeparam name="TMessageResult">The result type declared by the message.</typeparam>
    /// <param name="mediator">The core message mediator.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="settings">The settings controlling the mediation.</param>
    /// <param name="cancellationToken">Cancellation token for the mediation.</param>
    /// <returns>The result task awaited as a plain task by the untyped caller.</returns>
    private static Task<TMessageResult> MediateResultBearingAsync<TMessageResult>(
        MessageMediator mediator,
        object message,
        MessageMediationSettings settings,
        CancellationToken cancellationToken)
    {
        return MediateAsync(mediator, (IProducesResult<TMessageResult>) message, settings, cancellationToken);
    }

    /// <summary>
    ///     Mediates a message that declares no single result type through the void try-mediate path.
    /// </summary>
    /// <param name="mediator">The core message mediator.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="settings">The settings controlling the mediation.</param>
    /// <param name="cancellationToken">Cancellation token for the mediation.</param>
    /// <returns>The outcome, and the reason and code when a decision stopped the pipeline.</returns>
    private static async Task<MediationResult> TryMediateWithoutResultAsync(
        MessageMediator mediator,
        object message,
        MessageMediationSettings settings,
        CancellationToken cancellationToken)
    {
        var capture = new MediationEndingCapture();

        var request = new MessageMediationRequest<object, Task>
        {
            MessageResolveStrategy = new ActualTypeOrFirstAssignableTypeMessageResolveStrategy(),
            MessageMediationStrategy = new SingleAsyncHandlerMediationStrategy<object>(),
            Tags = settings.Routing.Tags,
            Items = WithEndingCapture(settings.Items, capture),
            Identity = settings.Identity,
            Cause = settings.Cause,
            HandlerPredicate = settings.Routing.HandlerPredicate
        };

        try
        {
            await mediator.Mediate(message, request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (MediationExceptionFilters.IsRefusal(exception))
        {
            EscapedRefusal.Record(capture, exception);
            return MediationResultFactory.FromCapture(capture);
        }

        return MediationResultFactory.FromCapture(capture);
    }

    /// <summary>
    ///     Mediates a result-bearing message through the generic try-mediate overload and drops the value, preserving
    ///     the outcome the caller branches on.
    /// </summary>
    /// <typeparam name="TMessageResult">The result type declared by the message.</typeparam>
    /// <param name="mediator">The core message mediator.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="settings">The settings controlling the mediation.</param>
    /// <param name="cancellationToken">Cancellation token for the mediation.</param>
    /// <returns>The outcome, and the reason and code when a decision stopped the pipeline.</returns>
    private static async Task<MediationResult> TryMediateResultBearingAsync<TMessageResult>(
        MessageMediator mediator,
        object message,
        MessageMediationSettings settings,
        CancellationToken cancellationToken)
    {
        var typed = await TryMediateAsync(mediator, (IProducesResult<TMessageResult>) message, settings, cancellationToken).ConfigureAwait(false);

        return typed.Outcome switch
        {
            MediationOutcome.Denied => MediationResult.Denied(typed.Reason, typed.Code),
            MediationOutcome.Invalid => MediationResult.Invalid(typed.Reason, typed.Code, typed.Failures),
            MediationOutcome.Answered => MediationResult.Answered(typed.Reason, typed.Code),
            _ => MediationResult.Succeeded()
        };
    }

    /// <summary>
    ///     Builds the untyped mediate delegate for one message runtime type.
    /// </summary>
    /// <param name="messageType">The message runtime type the delegate is built for.</param>
    /// <returns>The delegate that mediates messages of that type.</returns>
    private static Func<MessageMediator, object, MessageMediationSettings, CancellationToken, Task> CreateMediateDispatcher(Type messageType)
    {
        var resultType = FindSingleResultType(messageType);

        if (resultType is null)
        {
            return MediateWithoutResultAsync;
        }

        return MediateResultBearingMethod
            .MakeGenericMethod(resultType)
            .CreateDelegate<Func<MessageMediator, object, MessageMediationSettings, CancellationToken, Task>>();
    }

    /// <summary>
    ///     Builds the untyped try-mediate delegate for one message runtime type.
    /// </summary>
    /// <param name="messageType">The message runtime type the delegate is built for.</param>
    /// <returns>The delegate that mediates messages of that type and reports how the mediation ended.</returns>
    private static Func<MessageMediator, object, MessageMediationSettings, CancellationToken, Task<MediationResult>> CreateTryMediateDispatcher(Type messageType)
    {
        var resultType = FindSingleResultType(messageType);

        if (resultType is null)
        {
            return TryMediateWithoutResultAsync;
        }

        return TryMediateResultBearingMethod
            .MakeGenericMethod(resultType)
            .CreateDelegate<Func<MessageMediator, object, MessageMediationSettings, CancellationToken, Task<MediationResult>>>();
    }

    /// <summary>
    ///     Finds the single result type a message runtime type declares through
    ///     <see cref="IProducesResult{TMessageResult}" />.
    /// </summary>
    /// <param name="messageType">The message runtime type to inspect.</param>
    /// <returns>The declared result type, or <see langword="null" /> when the message declares none or several.</returns>
    private static Type? FindSingleResultType(Type messageType)
    {
        Type? resultType = null;

        foreach (var contract in messageType.GetInterfaces())
        {
            if (!contract.IsGenericType || contract.GetGenericTypeDefinition() != typeof(IProducesResult<>))
            {
                continue;
            }

            if (resultType is not null)
            {
                return null;
            }

            resultType = contract.GetGenericArguments()[0];
        }

        return resultType;
    }

    /// <summary>
    ///     Copies the caller's items and adds the ending capture the strategy fills in.
    /// </summary>
    /// <param name="items">The items the caller supplied.</param>
    /// <param name="capture">The capture to install.</param>
    /// <returns>The items dictionary to pass to the mediator.</returns>
    private static Dictionary<string, object> WithEndingCapture(
        IDictionary<string, object> items,
        MediationEndingCapture capture)
    {
        return new Dictionary<string, object>(items, StringComparer.Ordinal)
        {
            [MediationEndingCapture.ItemKey] = capture
        };
    }
}
