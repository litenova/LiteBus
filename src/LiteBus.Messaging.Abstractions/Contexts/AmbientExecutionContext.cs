using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Provides a static class for managing the ambient execution context.
/// </summary>
/// <remarks>
///     The ambient execution context is a thread-local storage mechanism that allows the execution context
///     to flow with the logical execution path, even across asynchronous operations. This is achieved using
///     <see cref="AsyncLocal{T}" />, which maintains the context value across async/await points.
///     The ambient execution context is used throughout the LiteBus framework to provide access to the
///     current execution context without having to pass it explicitly through method parameters.
/// </remarks>
public static class AmbientExecutionContext
{
    /// <summary>
    ///     Holds the ambient execution context for the current async flow.
    /// </summary>
    private static readonly AsyncLocal<IExecutionContext?> ExecutionContextLocal = new();

    /// <summary>
    ///     Holds the innermost live execution context scope for the current async flow.
    /// </summary>
    /// <remarks>
    ///     Dispose uses the scope chain to skip scopes that were disposed out of order, so a stale context is
    ///     never restored after its scope has ended.
    /// </remarks>
    private static readonly AsyncLocal<ExecutionContextScope?> ScopeLocal = new();

    /// <summary>
    ///     Gets or sets the current execution context associated with the ambient scope.
    /// </summary>
    /// <remarks>
    ///     This property allows getting or setting the execution context for the current logical execution path.
    ///     When set, the context will be available to all code executing in the same logical execution path,
    ///     even across asynchronous operations.
    ///     Setting this property to null clears the ambient execution context.
    ///     Accessing this property when no context has been set will throw a <see cref="NoExecutionContextException" />.
    /// </remarks>
    /// <exception cref="NoExecutionContextException">Thrown when attempting to get the current context when none has been set.</exception>
    public static IExecutionContext Current
    {
        get => ExecutionContextLocal.Value ?? throw new NoExecutionContextException();
        set => ExecutionContextLocal.Value = value;
    }

    /// <summary>
    ///     Gets a value indicating whether a current execution context exists.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> if a current execution context exists; otherwise, <see langword="false" />.
    /// </value>
    public static bool HasCurrent => ExecutionContextLocal.Value != null;

    /// <summary>
    ///     Gets the current execution context if it exists, or returns null if no context is set.
    /// </summary>
    /// <returns>The current execution context or null if no context has been set.</returns>
    public static IExecutionContext? GetCurrentOrDefault()
    {
        return ExecutionContextLocal.Value;
    }

    /// <summary>
    ///     Removes the ambient execution context for the current async flow and returns what was there.
    /// </summary>
    /// <returns>The execution context that was current, or <see langword="null" /> when none was set.</returns>
    /// <remarks>
    ///     A library-started root mediation calls this when it begins, so the root never inherits ambient context.
    /// </remarks>
    internal static IExecutionContext? TakeCurrent()
    {
        IExecutionContext? previous = ExecutionContextLocal.Value;
        ExecutionContextLocal.Value = null;
        return previous;
    }

    /// <summary>
    ///     Restores the ambient execution context saved by <see cref="TakeCurrent" />.
    /// </summary>
    /// <param name="previous">The execution context to restore, or <see langword="null" /> to leave the flow without one.</param>
    internal static void Restore(IExecutionContext? previous)
    {
        ExecutionContextLocal.Value = previous;
    }

    /// <summary>
    ///     Creates a new execution context scope that automatically restores the previous context when disposed.
    /// </summary>
    /// <param name="context">The execution context to use within the scope.</param>
    /// <returns>A disposable scope that restores the previous context when disposed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     Scopes nest in last-in, first-out order in normal use. Disposing a scope out of order leaves the
    ///     context of a still-live inner scope in place, and the inner scope restores the nearest live previous
    ///     context when it is disposed.
    /// </remarks>
    /// <example>
    ///     <code>
    /// // The mediator creates the context for each mediation. Outside the pipeline, reuse the
    /// // current context, or implement IExecutionContext (for example a test double) and scope it.
    /// IExecutionContext executionContext = AmbientExecutionContext.Current;
    /// 
    /// // Use the context within a scope
    /// using (AmbientExecutionContext.CreateScope(executionContext))
    /// {
    ///     // Code here has access to the execution context via AmbientExecutionContext.Current
    ///     var currentContext = AmbientExecutionContext.Current;
    ///     
    ///     // Perform operations with the context
    /// }
    /// // Previous context (if any) is automatically restored here
    /// </code>
    /// </example>
    public static ExecutionContextScope CreateScope(IExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return new ExecutionContextScope(context);
    }

    /// <summary>
    ///     Clears the ambient execution context for the current async flow.
    /// </summary>
    /// <remarks>
    ///     This method exists for test isolation. Production code should prefer disposing an
    ///     <see cref="ExecutionContextScope" /> created by <see cref="CreateScope" />.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void ResetForTesting()
    {
        ExecutionContextLocal.Value = null;
        ScopeLocal.Value = null;
    }

    /// <summary>
    ///     Represents a scope for an execution context that automatically restores the previous context when disposed.
    /// </summary>
    /// <remarks>
    ///     This class implements both <see cref="IDisposable" /> and <see cref="IAsyncDisposable" /> to support
    ///     both synchronous and asynchronous usage patterns. When the scope is disposed and its context is still
    ///     current, the previous execution context (if any) is restored. Disposing a scope while an inner scope
    ///     is still current leaves the inner context in place, and the inner scope later restores the nearest
    ///     live previous context instead of the disposed scope context.
    /// </remarks>
    public sealed class ExecutionContextScope : IDisposable, IAsyncDisposable
    {
        /// <summary>
        ///     The execution context this scope installed as current.
        /// </summary>
        private readonly IExecutionContext _newContext;

        /// <summary>
        ///     The execution context that was current before this scope was created.
        /// </summary>
        private readonly IExecutionContext? _previousContext;

        /// <summary>
        ///     The scope that was innermost when this scope was created, or <see langword="null" /> when none was.
        /// </summary>
        private readonly ExecutionContextScope? _previousScope;

        /// <summary>
        ///     Indicates whether this scope has already been disposed.
        /// </summary>
        private bool _disposed;

        /// <summary>
        ///     Initializes a new instance of the <see cref="ExecutionContextScope" /> class.
        /// </summary>
        /// <param name="newContext">The new execution context to set as current during this scope.</param>
        /// <exception cref="ArgumentNullException"><paramref name="newContext" /> is <see langword="null" />.</exception>
        internal ExecutionContextScope(IExecutionContext newContext)
        {
            ArgumentNullException.ThrowIfNull(newContext);

            _newContext = newContext;
            _previousScope = ScopeLocal.Value;
            _previousContext = GetCurrentOrDefault();
            ScopeLocal.Value = this;
            ExecutionContextLocal.Value = newContext;
        }

        /// <summary>
        ///     Asynchronously disposes the scope and restores the previous execution context.
        /// </summary>
        /// <returns>A <see cref="ValueTask" /> representing the asynchronous dispose operation.</returns>
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        /// <summary>
        ///     Disposes the scope and restores the nearest live previous execution context.
        /// </summary>
        /// <remarks>
        ///     The previous context is restored only when this scope is the innermost scope and its context is
        ///     still current. Checking which scope is innermost matters when nested scopes install the same
        ///     execution context instance, because comparing contexts alone cannot tell those scopes apart.
        ///     When an inner scope is still current, disposal leaves that context in place so the inner scope is
        ///     not cleared early, and the inner scope skips this disposed scope when it restores.
        /// </remarks>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (ReferenceEquals(ScopeLocal.Value, this)
                && ReferenceEquals(ExecutionContextLocal.Value, _newContext))
            {
                ExecutionContextLocal.Value = ContextToRestore();
            }

            if (ReferenceEquals(ScopeLocal.Value, this))
            {
                ScopeLocal.Value = NearestLivePreviousScope();
            }
        }

        /// <summary>
        ///     Resolves the context to restore when this scope is disposed while still current.
        /// </summary>
        /// <returns>
        ///     The context captured when this scope was created when the scope chain no longer matches that
        ///     captured context, else the context of the nearest live previous scope, else the context that was
        ///     current before the outermost disposed scope in the chain, else <see langword="null" />.
        /// </returns>
        /// <remarks>
        ///     The captured context stops matching the previous scope when the ambient value was changed outside
        ///     the scope chain after that previous scope was created, for example when
        ///     <see cref="AmbientExecutionContext.TakeCurrent" /> cleared it for a root mediation or when
        ///     <see cref="AmbientExecutionContext.Current" /> was set directly. Walking to the
        ///     previous scope then would leak that scope context into a flow that bypassed it, so the captured
        ///     context is restored instead. A disposed previous scope with the same mismatch contributes its own
        ///     captured context for the same reason.
        /// </remarks>
        private IExecutionContext? ContextToRestore()
        {
            if (_previousScope is not null
                && !ReferenceEquals(_previousContext, _previousScope._newContext))
            {
                return _previousContext;
            }

            ExecutionContextScope deepest = this;

            for (ExecutionContextScope? previous = _previousScope; previous is not null; previous = previous._previousScope)
            {
                if (!previous._disposed)
                {
                    return previous._newContext;
                }

                if (previous._previousScope is not null
                    && !ReferenceEquals(previous._previousContext, previous._previousScope._newContext))
                {
                    return previous._previousContext;
                }

                deepest = previous;
            }

            return deepest._previousContext;
        }

        /// <summary>
        ///     Resolves the nearest previous scope that has not been disposed.
        /// </summary>
        /// <returns>The nearest live previous scope, or <see langword="null" /> when none remains.</returns>
        private ExecutionContextScope? NearestLivePreviousScope()
        {
            for (ExecutionContextScope? previous = _previousScope; previous is not null; previous = previous._previousScope)
            {
                if (!previous._disposed)
                {
                    return previous;
                }
            }

            return null;
        }
    }
}
