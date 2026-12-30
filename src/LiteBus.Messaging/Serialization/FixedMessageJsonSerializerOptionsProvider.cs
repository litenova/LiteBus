using System;
using System.Text.Json;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Messaging;

/// <summary>
///     Supplies one shared <see cref="JsonSerializerOptions" /> instance to every durable feature.
/// </summary>
/// <remarks>
///     The provider <see cref="MessageModuleBuilder.UseSerializerOptions" /> registers, shared for the life of the
///     process.
/// </remarks>
public sealed class FixedMessageJsonSerializerOptionsProvider : IMessageJsonSerializerOptionsProvider
{
    private readonly JsonSerializerOptions _options;

    /// <summary>
    ///     Creates a provider exposing the shared options instance supplied.
    /// </summary>
    /// <param name="options">Shared JSON serializer options used for message payloads.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public FixedMessageJsonSerializerOptionsProvider(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <inheritdoc />
    public JsonSerializerOptions Options => _options;
}
