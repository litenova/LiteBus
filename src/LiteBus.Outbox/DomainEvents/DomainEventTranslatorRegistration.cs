using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Outbox.DomainEvents;

/// <summary>
///     Translates one domain event type into the messages to stage, either through a registered function or through a translator resolved from dependency injection.
/// </summary>
/// <param name="EventType">The closed domain event type this registration translates.</param>
/// <param name="TranslatorType">The translator type resolved from the dispatch scope, or <see langword="null" /> when a function translates the event.</param>
/// <param name="TranslateFunction">The registered translation function, or <see langword="null" /> when a translator type translates the event.</param>
/// <param name="Description">The builder call shape recorded for conflict messages, such as <c>TranslateDomainEvent&lt;OrderPlaced&gt;</c>.</param>
/// <param name="TranslateAsync">Translates one domain event into the messages to stage.</param>
internal sealed record DomainEventTranslatorRegistration(
    Type EventType,
    Type? TranslatorType,
    Delegate? TranslateFunction,
    string Description,
    Func<object, DomainEventTranslationContext, CancellationToken, ValueTask<IReadOnlyList<object>>> TranslateAsync)
{
    internal static DomainEventTranslatorRegistration ForFunction<TEvent>(Func<TEvent, IReadOnlyList<object>> translate)
        where TEvent : notnull
    {
        ArgumentNullException.ThrowIfNull(translate);

        var eventType = ThrowIfOpenEventType(typeof(TEvent));

        return new DomainEventTranslatorRegistration(
            eventType,
            null,
            translate,
            $"TranslateDomainEvent<{eventType.FullName}>",
            (domainEvent, _, _) => new ValueTask<IReadOnlyList<object>>(translate((TEvent) domainEvent)));
    }

    internal static DomainEventTranslatorRegistration ForTranslator<TEvent, TTranslator>()
        where TEvent : notnull
        where TTranslator : class, IDomainEventTranslator<TEvent>
    {
        var eventType = ThrowIfOpenEventType(typeof(TEvent));
        var translatorType = typeof(TTranslator);

        if (translatorType.ContainsGenericParameters)
        {
            throw new ArgumentException(
                "Domain event translators must use a closed translator type. Register each closed translator shape explicitly.",
                nameof(TTranslator));
        }

        return new DomainEventTranslatorRegistration(
            eventType,
            translatorType,
            null,
            $"TranslateDomainEvent<{eventType.FullName}, {translatorType.FullName}>",
            TranslateWith<TEvent, TTranslator>);
    }

    internal static DomainEventTranslatorRegistration ForTranslator(Type eventType, Type translatorType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        ArgumentNullException.ThrowIfNull(translatorType);

        eventType = ThrowIfOpenEventType(eventType);

        if (translatorType is not { IsClass: true, IsAbstract: false } || translatorType.ContainsGenericParameters)
        {
            throw new ArgumentException(
                "Domain event translators must use a closed, constructible translator type. " +
                "Register each closed translator shape explicitly.",
                nameof(translatorType));
        }

        var translatorContract = typeof(IDomainEventTranslator<>).MakeGenericType(eventType);

        if (!translatorContract.IsAssignableFrom(translatorType))
        {
            throw new ArgumentException(
                $"Translator type '{translatorType.FullName}' does not translate domain event '{eventType.FullName}'.",
                nameof(translatorType));
        }

        var translate = TranslateWithMethod
            .MakeGenericMethod(eventType, translatorType)
            .CreateDelegate<Func<object, DomainEventTranslationContext, CancellationToken, ValueTask<IReadOnlyList<object>>>>();

        return new DomainEventTranslatorRegistration(
            eventType,
            translatorType,
            null,
            $"TranslateDomainEvent<{eventType.FullName}, {translatorType.FullName}>",
            translate);
    }

    internal static Type ThrowIfOpenEventType(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);

        if (eventType.ContainsGenericParameters)
        {
            throw new ArgumentException(
                "Domain event decisions must use a closed event type. Register each closed event shape with its own decision.",
                nameof(eventType));
        }

        return eventType;
    }

    private static readonly MethodInfo TranslateWithMethod = typeof(DomainEventTranslatorRegistration)
        .GetMethod(nameof(TranslateWith), BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException($"Could not resolve {nameof(TranslateWith)}.");

    private static async ValueTask<IReadOnlyList<object>> TranslateWith<TEvent, TTranslator>(
        object domainEvent,
        DomainEventTranslationContext context,
        CancellationToken cancellationToken)
        where TEvent : notnull
        where TTranslator : class, IDomainEventTranslator<TEvent>
    {
        var translator = context.ServiceProvider.GetService(typeof(TTranslator)) as IDomainEventTranslator<TEvent>;

        if (translator is null)
        {
            throw new MessageFaultException(
                context.MediatedMessageType,
                DomainEventFaultCodes.TranslatorMissing,
                $"No translator '{typeof(TTranslator).FullName}' is registered for domain event '{typeof(TEvent).FullName}'. " +
                "Register the translator in dependency injection before collecting the domain event.");
        }

        return await translator.TranslateAsync((TEvent) domainEvent, context, cancellationToken).ConfigureAwait(false);
    }
}
