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
    /// <summary>
    ///     The execution context whose result this post-handler replaces.
    /// </summary>
    private readonly IExecutionContext _executionContext;

    /// <summary>
    ///     Initializes a new instance of the <see cref="TrimProductNamePostHandler" /> class.
    /// </summary>
    /// <param name="executionContext">The execution context whose result this post-handler replaces.</param>
    public TrimProductNamePostHandler(IExecutionContext executionContext)
    {
        ArgumentNullException.ThrowIfNull(executionContext);

        _executionContext = executionContext;
    }

    /// <inheritdoc />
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
