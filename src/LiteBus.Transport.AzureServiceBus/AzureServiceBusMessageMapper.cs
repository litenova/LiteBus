using System;
using System.Collections.Generic;
using System.Globalization;
using Azure.Messaging.ServiceBus;
using LiteBus.Transport.Abstractions;

namespace LiteBus.Transport.AzureServiceBus;

/// <summary>
///     Maps between LiteBus transport messages and Azure Service Bus broker messages.
/// </summary>
internal static class AzureServiceBusMessageMapper
{
    internal static ServiceBusMessage ToServiceBusMessage(TransportPublishRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var message = new ServiceBusMessage(request.Body)
        {
            ContentType = request.ContentType,
            CorrelationId = request.CorrelationId,
            Subject = request.Route
        };

        // MessageId is optional on the request, but the SDK setter rejects null, so it is only copied when supplied.
        if (request.MessageId is not null)
        {
            message.MessageId = request.MessageId;
        }

        ApplyHeaders(message, request.Headers);
        return message;
    }

    internal static TransportMessage ToTransportMessage(
        ServiceBusReceivedMessage message,
        string destination,
        TransportConsumerAckHandlers ackHandlers)
    {
        ArgumentNullException.ThrowIfNull(ackHandlers);

        return new TransportMessage
        {
            MessagingSystem = TransportMessagingSystems.ServiceBus,
            Body = message.Body,
            Headers = CopyApplicationProperties(message.ApplicationProperties),
            Destination = destination,
            Route = message.Subject,
            MessageId = message.MessageId,
            CorrelationId = message.CorrelationId,
            Redelivered = message.DeliveryCount > 1,
            AckAsync = ackHandlers.AckAsync,
            NackAsync = ackHandlers.NackAsync
        };
    }

    private static void ApplyHeaders(ServiceBusMessage message, IReadOnlyDictionary<string, object?>? headers)
    {
        if (headers is null || headers.Count == 0)
        {
            return;
        }

        foreach (var (name, value) in headers)
        {
            message.ApplicationProperties[name] = ConvertHeaderValue(value);
        }
    }

    private static object ConvertHeaderValue(object? value)
    {
        return value switch
        {
            null => string.Empty,
            string text => text,
            int number => number,
            long number => number,
            bool flag => flag,
            double number => number,
            float number => number,
            decimal number => number,
            DateTimeOffset timestamp => timestamp.ToString("O", CultureInfo.InvariantCulture),
            DateTime timestamp => timestamp.ToString("O", CultureInfo.InvariantCulture),
            byte[] bytes => bytes,
            ReadOnlyMemory<byte> memory => memory.ToArray(),
            Memory<byte> memory => memory.ToArray(),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
        };
    }

    private static Dictionary<string, object?> CopyApplicationProperties(
        IReadOnlyDictionary<string, object> properties)
    {
        if (properties.Count == 0)
        {
            return new Dictionary<string, object?>(StringComparer.Ordinal);
        }

        var headers = new Dictionary<string, object?>(properties.Count, StringComparer.Ordinal);

        foreach (var (name, value) in properties)
        {
            headers[name] = value;
        }

        return headers;
    }
}
