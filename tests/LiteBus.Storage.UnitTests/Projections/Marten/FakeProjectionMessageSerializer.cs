using System.Text.Json;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Storage.UnitTests.Projections.Marten;

/// <summary>
///     System.Text.Json message serializer for the projection runner tests.
/// </summary>
internal sealed class FakeProjectionMessageSerializer : IMessageSerializer
{
    public Task<string> SerializeAsync<TMessage>(TMessage message, CancellationToken cancellationToken = default)
        where TMessage : notnull
    {
        return Task.FromResult(JsonSerializer.Serialize(message));
    }

    public Task<object> DeserializeAsync(Type messageType, string payload, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(JsonSerializer.Deserialize(payload, messageType)!);
    }
}
