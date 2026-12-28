using System;
using System.Threading.Tasks;

namespace LiteBus.Runtime.Abstractions;

/// <summary>
///     Scopes dependency resolution for one message dispatch operation.
/// </summary>
/// <remarks>
///     Create one scope per dispatch and dispose it when the dispatch completes. Resolve dispatch dependencies
///     through <see cref="ServiceProvider" /> only while the scope is alive.
/// </remarks>
/// <example>
///     Resolve a scoped service for one dispatch and dispose the scope:
///     <code>
///         using var scope = scopeFactory.CreateScope();
///         var handler = (IOrderHandler) scope.ServiceProvider.GetService(typeof(IOrderHandler));
///     </code>
/// </example>
public interface IMessageDispatchScope : IDisposable, IAsyncDisposable
{
    /// <summary>
    ///     Scoped provider that resolves dispatch dependencies for this scope.
    /// </summary>
    /// <value>The scoped provider, valid for the lifetime of this scope.</value>
    IServiceProvider ServiceProvider { get; }
}
