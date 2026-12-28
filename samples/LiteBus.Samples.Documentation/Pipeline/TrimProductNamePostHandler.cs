using LiteBus.Messaging.Abstractions;
using LiteBus.Queries.Abstractions;

// <docs-snippet pipeline-query-post-handler>
namespace LiteBus.Samples.Documentation.Pipeline;

/// <summary>
///     Replaces the product query result with a copy whose name is trimmed, after the handler returns.
/// </summary>
/// <remarks>
///     A post-handler may replace the result only with a value of the declared result type. The mediation casts
///     the replacement to <see cref="ProductDto" /> before returning it to the caller, so storing any other type
///     throws when the caller receives the result.
/// </remarks>
public sealed class TrimProductNamePostHandler : IQueryPostHandler<GetProductByIdQuery, ProductDto>
{
    private readonly IExecutionContext _executionContext;

    public TrimProductNamePostHandler(IExecutionContext executionContext)
    {
        ArgumentNullException.ThrowIfNull(executionContext);

        _executionContext = executionContext;
    }

    public Task PostHandleAsync(GetProductByIdQuery message, ProductDto? messageResult, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (messageResult is not null)
        {
            _executionContext.MessageResult = messageResult with { Name = messageResult.Name.Trim() };
        }

        return Task.CompletedTask;
    }
}
// </docs-snippet>
