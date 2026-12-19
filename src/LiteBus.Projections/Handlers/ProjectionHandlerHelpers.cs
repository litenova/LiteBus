using System;
using System.Linq;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Projections;

/// <summary>
///     Shared descriptor lookup and event-identifier resolution for projection event handlers.
/// </summary>
internal static class ProjectionHandlerHelpers
{
    /// <summary>
    ///     Finds the single registration for one projection runtime type.
    /// </summary>
    /// <param name="projection">The projection instance the handler was built around.</param>
    /// <param name="projections">The projection registry holding every registration.</param>
    /// <param name="registerMethodName">The builder method name suggested when no registration is found.</param>
    /// <returns>The registration for <paramref name="projection" />.</returns>
    /// <exception cref="InvalidOperationException">
    ///     No registration uses the runtime type of <paramref name="projection" />, or several do.
    /// </exception>
    internal static ProjectionDescriptor FindDescriptor(
        object projection,
        IProjectionRegistry projections,
        string registerMethodName)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(projections);
        ArgumentException.ThrowIfNullOrWhiteSpace(registerMethodName);

        var projectionType = projection.GetType();

        return projections.List().Where(descriptor => descriptor.ProjectionType == projectionType).ToList() switch
        {
            [var single] => single,
            [] => throw new InvalidOperationException(
                $"No projection is registered for projection type '{projectionType.FullName}'. Register it with ProjectionModuleBuilder.{registerMethodName} before resolving its handler."),
            var many => throw new InvalidOperationException(
                $"Projection type '{projectionType.FullName}' is registered under several names " +
                $"({string.Join(", ", many.Select(descriptor => $"'{descriptor.ProjectionName}'"))}), " +
                "so its handler cannot choose one. Register the projection once."),
        };
    }

    /// <summary>
    ///     Resolves and validates the durable event identifier for the handled event.
    /// </summary>
    /// <typeparam name="TEvent">The event type handled by the projection.</typeparam>
    /// <param name="descriptor">The projection descriptor that may supply an explicit identifier selector.</param>
    /// <param name="executionContext">The execution context of the mediation being handled.</param>
    /// <param name="message">The event instance being handled.</param>
    /// <returns>The non-empty durable event identifier used for deduplication.</returns>
    internal static string ResolveEventId<TEvent>(
        ProjectionDescriptor descriptor,
        IExecutionContext executionContext,
        TEvent message)
        where TEvent : notnull
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(executionContext);
        ArgumentNullException.ThrowIfNull(message);

        var selector = descriptor.EventIdSelector;
        var eventId = selector is null
            ? ProjectionEventIdResolver.ResolveFromContext(executionContext)
            : selector(message);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        return eventId;
    }
}
