using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Queries.Abstractions;
using LiteBus.Auditing.Abstractions;

namespace LiteBus.Auditing.Recording;

/// <summary>
///     Writes an audit record when any query mediation ends.
/// </summary>
/// <remarks>
///     Registered by <see cref="AuditingModuleBuilder.ForQueries" />. Reads are audited for the same reason writes are:
///     a review asks who looked at sensitive data, and a refused read is the entry that matters most.
/// </remarks>
[HandlerPriority(HandlerPriorities.Observability)]
internal sealed class QueryAuditCompletionHandler : IQueryCompletionHandler
{
    private readonly IAuditRecordWriter _writer;

    public QueryAuditCompletionHandler(IAuditRecordWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        _writer = writer;
    }

    /// <inheritdoc />
    public Task HandleCompletionAsync(MessageCompletionContext<IQuery> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return _writer.WriteAsync(context.AsUntyped(), cancellationToken);
    }
}
