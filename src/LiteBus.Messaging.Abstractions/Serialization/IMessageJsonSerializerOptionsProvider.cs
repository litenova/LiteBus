using System.Text.Json;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Supplies the serializer options for the default message serializer and the single source of the wire format.
/// </summary>
/// <remarks>
///     Outbox, inbox, sagas, and idempotency serialize envelope payloads through
///     <see cref="IMessageSerializer" />, and the default serializer reads its options here. The default
///     options are web defaults, camel case. Replace this port at the composition root through
///     <c>MessageModuleBuilder.UseSerializerOptions</c> or <c>UseSerializerOptionsProvider</c>. A custom
///     serializer that does not read this port decides its own format, and composing one with custom
///     options fails composition.
/// </remarks>
public interface IMessageJsonSerializerOptionsProvider
{
    /// <summary>
    ///     Serializer options used by the default message serializer.
    /// </summary>
    /// <value>
    ///     Shared options instance. Do not mutate it after the host starts serializing.
    /// </value>
    JsonSerializerOptions Options { get; }
}
