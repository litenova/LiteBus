using System;
using System.Linq;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Projections;

/// <summary>
///     Shared descriptor lookup and event-identifier resolution for projection event handlers.
/// </summary>
internal static class ProjectionHandlerHelpers
{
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
