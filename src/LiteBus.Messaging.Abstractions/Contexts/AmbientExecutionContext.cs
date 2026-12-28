using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Carries the current mediation's execution context across asynchronous operations in a flow, backed by
///     <see cref="AsyncLocal{T}" />.
/// </summary>
/// <remarks>
///     The value flows with the logical execution path across asynchronous operations. Code in the flow reads
///     <see cref="Current" /> instead of receiving the context as a parameter.
/// </remarks>
public static class AmbientExecutionContext
{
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
    ///     Holds the current execution context for this async flow.
    /// </summary>
    /// <value>
    ///     The context for this flow. Setting <see langword="null" /> clears it. Getting it with no context set throws
    ///     <see cref="NoExecutionContextException" />.
    /// </value>
    /// <exception cref="NoExecutionContextException">No context is set for this flow.</exception>
    /// <remarks>
    ///     The value set here is available to all code in the same logical execution path, across asynchronous operations.
    /// </remarks>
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
    ///     Returns the current execution context for this flow, or <see langword="null" /> when none is set.
    /// </summary>
    /// <returns>The current execution context, or <see langword="null" /> when none is set.</returns>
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
    ///     Makes a context current until disposed, then restores the previous context.
    /// </summary>
    /// <remarks>
    ///     Disposing the innermost scope restores the previous context. Disposing while an inner scope is still
    ///     current leaves the inner context in place; the inner scope then restores the nearest live previous
    ///     context instead of the disposed scope context.
    /// </remarks>
    public sealed class ExecutionContextScope : IDisposable, IAsyncDisposable
    {
        private readonly IExecutionContext _newContext;

        private readonly IExecutionContext? _previousContext;

        private readonly ExecutionContextScope? _previousScope;

        private bool _disposed;

        /// <summary>
        ///     Creates a scope that makes <paramref name="newContext" /> current until disposed.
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
        ///     Disposes the scope asynchronously and restores the previous execution context.
        /// </summary>
        /// <returns>A task that completes when the scope has been disposed.</returns>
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
