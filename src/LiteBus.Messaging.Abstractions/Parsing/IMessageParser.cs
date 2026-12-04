namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Non-generic marker interface implemented by every inbound message parser.
/// </summary>
public interface IMessageParser : IMessagePreStageHandler
{
}
