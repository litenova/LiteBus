using System.Text.Json;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Messaging;

/// <summary>
///     Supplies the default <see cref="JsonSerializerOptions" /> for message payloads: web defaults unless the
///     application states its own options.
/// </summary>
/// <remarks>
///     Registered as the <see cref="IMessageJsonSerializerOptionsProvider" /> LiteBus default when the messaging
///     module builds without an explicit options registration. Web defaults use camel case. An application states its
///     own wire format with <c>MessageModuleBuilder.UseSerializerOptions</c> or replaces the port; the composition
///     model records the replacement.
/// </remarks>
public sealed class DefaultMessageJsonSerializerOptionsProvider : IMessageJsonSerializerOptionsProvider
{
    private readonly JsonSerializerOptions _options;

    /// <summary>
    ///     Creates a provider over the options to expose, or web defaults when none are supplied.
    /// </summary>
    /// <param name="options">Options to expose, or <see langword="null" /> for web defaults.</param>
    public DefaultMessageJsonSerializerOptionsProvider(JsonSerializerOptions? options = null)
    {
        _options = options ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
    }

    /// <inheritdoc />
    public JsonSerializerOptions Options => _options;
}
