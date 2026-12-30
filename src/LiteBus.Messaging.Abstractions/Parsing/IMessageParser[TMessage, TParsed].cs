using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Validates and parses a raw inbound message into a strongly-typed representation once during the Validation pre-stage.
/// </summary>
/// <typeparam name="TMessage">The raw inbound message type the parser accepts.</typeparam>
/// <typeparam name="TParsed">The strongly-typed parsed payload made available through <see cref="IParsedMessage{TParsed}" />.</typeparam>
/// <example>
///     <code><![CDATA[
/// var result = await parser.ParseAsync(rawWebhook, cancellationToken);
///
/// if (result is ParseResult<ParsedWebhook>.Valid valid)
/// {
///     await mediatedWith(valid.Value);
/// }
/// ]]></code>
/// </example>
public interface IMessageParser<in TMessage, TParsed> : IMessageParser
    where TMessage : notnull
{
    /// <summary>
    ///     Validates and parses <paramref name="message" /> into <typeparamref name="TParsed" />.
    /// </summary>
    /// <param name="message">The raw inbound message to parse.</param>
    /// <param name="cancellationToken">Cancels parsing before it completes.</param>
    /// <returns>
    ///     <see cref="ParseResult{TParsed}.Valid" /> when the message is valid, or
    ///     <see cref="ParseResult{TParsed}.Invalid" /> with all validation failures.
    /// </returns>
    Task<ParseResult<TParsed>> ParseAsync(TMessage message, CancellationToken cancellationToken = default);
}
