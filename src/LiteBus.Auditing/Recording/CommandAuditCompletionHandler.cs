using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Auditing.Abstractions;

namespace LiteBus.Auditing.Recording;

/// <summary>
///     Writes an audit record when any command mediation ends.
/// </summary>
/// <remarks>
///     Registered by <see cref="AuditingModuleBuilder.ForCommands" />. It runs at the completion stage, so a command
///     that was refused or that failed leaves a record just as a successful one does.
/// </remarks>
[HandlerPriority(HandlerPriorities.Observability)]
internal sealed class CommandAuditCompletionHandler : ICommandCompletionHandler
{
    private readonly IAuditRecordWriter _writer;

    public CommandAuditCompletionHandler(IAuditRecordWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        _writer = writer;
    }

    /// <inheritdoc />
    public Task HandleCompletionAsync(MessageCompletionContext<ICommand> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return _writer.WriteAsync(context.AsUntyped(), cancellationToken);
    }
}
