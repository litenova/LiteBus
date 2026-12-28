using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using Amazon.SQS.Model;
using LiteBus.Transport.Abstractions;

namespace LiteBus.Transport.AwsSqs;

/// <summary>
///     Maps between LiteBus transport messages and Amazon SQS broker messages.
/// </summary>
internal static class SqsMessageMapper
{
    private const string Base64ContentEncoding = "base64";

    private const string PackedHeadersAttribute = "litebus-headers";

    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private const string FifoQueueSuffix = ".fifo";

    /// <summary>
    ///     Creates an SQS send request from a LiteBus publish request.
    /// </summary>
    /// <remarks>
    ///     FIFO destinations (queue URLs ending in <c>.fifo</c>) also carry <c>MessageDeduplicationId</c> and
    ///     <c>MessageGroupId</c> from <see cref="TransportPublishRequest.DeduplicationKey" /> and
    ///     <see cref="TransportPublishRequest.MessageGroupId" />; standard queues carry neither.
    /// </remarks>
    /// <param name="request">The publish request describing destination, body, and headers.</param>
    /// <returns>The send request ready for the SQS client.</returns>
    internal static SendMessageRequest ToSendMessageRequest(TransportPublishRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var body = request.Body.Span;
        var useBase64 = !IsValidUtf8Text(body);

        // AWSSDK 4 stopped initializing collection properties, so an attribute dictionary assigned here is the only
        // thing that keeps the writes below from dereferencing null.
        var sendRequest = new SendMessageRequest
        {
            QueueUrl = request.Destination,
            MessageBody = useBase64
                ? Convert.ToBase64String(body)
                : Encoding.UTF8.GetString(body),
            MessageAttributes = new Dictionary<string, MessageAttributeValue>(StringComparer.Ordinal)
        };

        ApplyHeaders(sendRequest, request.Headers);

        if (useBase64)
        {
            sendRequest.MessageAttributes[TransportHeaders.ContentEncoding] =
                CreateStringAttribute(Base64ContentEncoding);
        }

        if (!string.IsNullOrWhiteSpace(request.MessageId))
        {
            sendRequest.MessageAttributes[TransportHeaders.MessageId] = CreateStringAttribute(request.MessageId);
        }

        if (!string.IsNullOrWhiteSpace(request.CorrelationId))
        {
            sendRequest.MessageAttributes[TransportHeaders.CorrelationId] =
                CreateStringAttribute(request.CorrelationId);
        }

        if (!string.IsNullOrWhiteSpace(request.Route))
        {
            sendRequest.MessageAttributes[TransportHeaders.Route] = CreateStringAttribute(request.Route);
        }

        if (!string.IsNullOrWhiteSpace(request.ContentType))
        {
            sendRequest.MessageAttributes[TransportHeaders.ContentType] = CreateStringAttribute(request.ContentType);
        }

        ApplyFifoFields(sendRequest, request);

        if (!useBase64)
        {
            sendRequest.MessageAttributes.Remove(TransportHeaders.ContentEncoding);
        }

        PackHeadersIfNeeded(sendRequest);
        return sendRequest;
    }

    internal static TransportMessage ToTransportMessage(
        Message message,
        string queueUrl,
        TransportConsumerAckHandlers ackHandlers)
    {
        ArgumentNullException.ThrowIfNull(ackHandlers);

        var body = DecodeBody(message);
        var headers = CopyMessageAttributes(message.MessageAttributes);
        ExpandPackedHeaders(headers);
        var liteBusMessageId = GetAttribute(headers, TransportHeaders.MessageId);

        return new TransportMessage
        {
            MessagingSystem = TransportMessagingSystems.AmazonSqs,
            Body = body,
            Headers = headers,
            Destination = queueUrl,
            Route = GetAttribute(headers, TransportHeaders.Route),
            MessageId = string.IsNullOrWhiteSpace(liteBusMessageId) ? message.MessageId : liteBusMessageId,
            CorrelationId = GetAttribute(headers, TransportHeaders.CorrelationId),
            Redelivered = message.Attributes?.TryGetValue("ApproximateReceiveCount", out var count) == true &&
                          int.TryParse(count, NumberStyles.Integer, CultureInfo.InvariantCulture, out var receiveCount) &&
                          receiveCount > 1,
            AckAsync = ackHandlers.AckAsync,
            NackAsync = ackHandlers.NackAsync
        };
    }

    private static byte[] DecodeBody(Message message)
    {
        var rawBody = message.Body ?? string.Empty;

        if (message.MessageAttributes?.TryGetValue(TransportHeaders.ContentEncoding, out var encoding) == true &&
            string.Equals(encoding.StringValue, Base64ContentEncoding, StringComparison.Ordinal))
        {
            return Convert.FromBase64String(rawBody);
        }

        return StrictUtf8.GetBytes(rawBody);
    }

    private static bool IsValidUtf8Text(ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty)
        {
            return true;
        }

        string text;

        try
        {
            text = StrictUtf8.GetString(body);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }

        for (var index = 0; index < text.Length; index++)
        {
            var codePoint = char.ConvertToUtf32(text, index);

            if (char.IsHighSurrogate(text[index]))
            {
                index++;
            }

            if (!IsAllowedSqsCodePoint(codePoint))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAllowedSqsCodePoint(int codePoint)
    {
        return codePoint is 0x9 or 0xA or 0xD ||
               codePoint is >= 0x20 and <= 0xD7FF ||
               codePoint is >= 0xE000 and <= 0xFFFD ||
               codePoint is >= 0x10000 and <= 0x10FFFF;
    }

    private static void ApplyHeaders(SendMessageRequest sendRequest, IReadOnlyDictionary<string, object?>? headers)
    {
        if (headers is null || headers.Count == 0)
        {
            return;
        }

        foreach (var (name, value) in headers)
        {
            if (value is null || string.Equals(name, PackedHeadersAttribute, StringComparison.Ordinal))
            {
                continue;
            }

            sendRequest.MessageAttributes[name] = CreateStringAttribute(
                Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty);
        }
    }

    private static void PackHeadersIfNeeded(SendMessageRequest sendRequest)
    {
        if (sendRequest.MessageAttributes.Count <= 10)
        {
            return;
        }

        var packedHeaders = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (name, value) in sendRequest.MessageAttributes.ToArray())
        {
            if (IsReservedAttribute(name))
            {
                continue;
            }

            sendRequest.MessageAttributes.Remove(name);

            if (value.StringValue is not null)
            {
                packedHeaders[name] = value.StringValue;
            }
        }

        sendRequest.MessageAttributes[PackedHeadersAttribute] = CreateStringAttribute(
            JsonSerializer.Serialize(packedHeaders));
    }

    private static void ExpandPackedHeaders(Dictionary<string, object?> headers)
    {
        if (!headers.TryGetValue(PackedHeadersAttribute, out var packedValue) ||
            packedValue is not string packedHeaders)
        {
            return;
        }

        headers.Remove(PackedHeadersAttribute);
        var unpackedHeaders = JsonSerializer.Deserialize<Dictionary<string, string>>(packedHeaders);

        if (unpackedHeaders is null)
        {
            return;
        }

        foreach (var (name, value) in unpackedHeaders)
        {
            if (!headers.ContainsKey(name))
            {
                headers[name] = value;
            }
        }
    }

    private static bool IsReservedAttribute(string name)
    {
        return string.Equals(name, PackedHeadersAttribute, StringComparison.Ordinal) ||
               string.Equals(name, TransportHeaders.ContentEncoding, StringComparison.Ordinal) ||
               string.Equals(name, TransportHeaders.MessageId, StringComparison.Ordinal) ||
               string.Equals(name, TransportHeaders.CorrelationId, StringComparison.Ordinal) ||
               string.Equals(name, TransportHeaders.Route, StringComparison.Ordinal) ||
               string.Equals(name, TransportHeaders.ContentType, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Applies FIFO ordering fields to the send request when the destination is a FIFO queue.
    /// </summary>
    /// <remarks>
    ///     Standard queues carry neither field. SQS rejects FIFO parameters on non-FIFO destinations, so the
    ///     request fields stay transport-neutral and only take effect on queue URLs ending in <c>.fifo</c>.
    /// </remarks>
    /// <param name="sendRequest">The send request receiving FIFO fields.</param>
    /// <param name="request">The publish request supplying group and deduplication values.</param>
    private static void ApplyFifoFields(SendMessageRequest sendRequest, TransportPublishRequest request)
    {
        if (!IsFifoQueue(request.Destination))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(request.DeduplicationKey))
        {
            sendRequest.MessageDeduplicationId = request.DeduplicationKey;
        }

        if (!string.IsNullOrWhiteSpace(request.MessageGroupId))
        {
            sendRequest.MessageGroupId = request.MessageGroupId;
        }
    }

    private static bool IsFifoQueue(string queueUrl)
    {
        return queueUrl.EndsWith(FifoQueueSuffix, StringComparison.Ordinal);
    }

    private static MessageAttributeValue CreateStringAttribute(string value)
    {
        return new MessageAttributeValue
        {
            DataType = "String",
            StringValue = value
        };
    }

    private static Dictionary<string, object?> CopyMessageAttributes(
        Dictionary<string, MessageAttributeValue>? attributes)
    {
        if (attributes is null || attributes.Count == 0)
        {
            return new Dictionary<string, object?>(StringComparer.Ordinal);
        }

        var headers = new Dictionary<string, object?>(attributes.Count, StringComparer.Ordinal);

        foreach (var (name, value) in attributes)
        {
            headers[name] = value.StringValue ?? string.Empty;
        }

        return headers;
    }

    private static string? GetAttribute(Dictionary<string, object?> headers, string name)
    {
        return headers.TryGetValue(name, out var value) ? Convert.ToString(value, CultureInfo.InvariantCulture) : null;
    }
}
