using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Mediator;

/// <summary>
///     Retains a dispatch scope until an asynchronous mediation result completes.
/// </summary>
internal static class MediationScopeRetention
{
    private static readonly MethodInfo RetainGenericTaskMethod = typeof(MediationScopeRetention)
        .GetMethod(nameof(RetainGenericTaskAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>
    ///     Retains the supplied scope until the mediation result completes or is disposed.
    /// </summary>
    /// <typeparam name="TResult">The mediation result type.</typeparam>
    /// <param name="result">The mediation result returned by the strategy.</param>
    /// <param name="resourceScope">The mediation resources to dispose when mediation completes.</param>
    /// <returns>The mediation result with scope retention attached when required.</returns>
    public static TResult RetainUntilPipelineCompletes<TResult>(TResult result, MediationResourceScope resourceScope)
    {
        if (result is Task task)
        {
            return (TResult) RetainTask(task, resourceScope);
        }

        var asyncEnumerableType = GetAsyncEnumerableElementType(result);

        if (asyncEnumerableType is not null)
        {
            var wrapperType = typeof(ScopeRetainedAsyncEnumerable<>).MakeGenericType(asyncEnumerableType);
            var wrapped = Activator.CreateInstance(wrapperType, result, resourceScope);

            return (TResult) wrapped!;
        }

        resourceScope.Dispose();
        return result;
    }

    private static object RetainTask(Task task, MediationResourceScope resourceScope)
    {
        var resultType = GetTaskResultType(task.GetType());

        if (resultType is null)
        {
            return RetainTaskAsync(task, resourceScope);
        }

        return RetainGenericTaskMethod
            .MakeGenericMethod(resultType)
            .Invoke(null, [task, resourceScope])!;
    }

    private static Type? GetTaskResultType(Type taskType)
    {
        for (var candidate = taskType; candidate is not null; candidate = candidate.BaseType)
        {
            if (candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(Task<>))
            {
                return candidate.GenericTypeArguments[0];
            }
        }

        return null;
    }

    private static async Task RetainTaskAsync(Task task, MediationResourceScope resourceScope)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        finally
        {
            await resourceScope.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async Task<T> RetainGenericTaskAsync<T>(Task task, MediationResourceScope resourceScope)
    {
        try
        {
            return await ((Task<T>) task).ConfigureAwait(false);
        }
        finally
        {
            await resourceScope.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static Type? GetAsyncEnumerableElementType<TResult>(TResult result)
    {
        if (result is null)
        {
            return null;
        }

        foreach (var candidate in result.GetType().GetInterfaces())
        {
            if (candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>))
            {
                return candidate.GenericTypeArguments[0];
            }
        }

        return null;
    }

    private sealed class ScopeRetainedAsyncEnumerable<T> : IAsyncEnumerable<T>
    {
        private readonly IAsyncEnumerable<T> _source;

        private readonly MediationResourceScope _resourceScope;

        private int _enumerationStarted;

        public ScopeRetainedAsyncEnumerable(IAsyncEnumerable<T> source, MediationResourceScope resourceScope)
        {
            _source = source;
            _resourceScope = resourceScope;
        }

        /// <inheritdoc />
        public IAsyncEnumerator<T> GetAsyncEnumerator(System.Threading.CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _enumerationStarted, 1) != 0)
            {
                throw new InvalidOperationException(
                    "A mediated asynchronous stream can be enumerated only once because it owns one dispatch scope.");
            }

            try
            {
                return new ScopeRetainedAsyncEnumerator(_source.GetAsyncEnumerator(cancellationToken), _resourceScope);
            }
            catch
            {
                _resourceScope.Dispose();
                throw;
            }
        }

        /// <summary>
        ///     Wraps an asynchronous enumerator and disposes the dispatch scope when enumeration completes.
        /// </summary>
        private sealed class ScopeRetainedAsyncEnumerator : IAsyncEnumerator<T>
        {
            private readonly IAsyncEnumerator<T> _source;

            private readonly MediationResourceScope _resourceScope;

            private bool _resourceScopeDisposed;

            public ScopeRetainedAsyncEnumerator(IAsyncEnumerator<T> source, MediationResourceScope resourceScope)
            {
                _source = source;
                _resourceScope = resourceScope;
            }

            /// <inheritdoc />
            public T Current => _source.Current;

            /// <inheritdoc />
            public async ValueTask<bool> MoveNextAsync()
            {
                bool hasNext;

                try
                {
                    hasNext = await _source.MoveNextAsync().ConfigureAwait(false);
                }
                catch
                {
                    await DisposeScopeAsync().ConfigureAwait(false);
                    throw;
                }

                if (!hasNext)
                {
                    await DisposeScopeAsync().ConfigureAwait(false);
                }

                return hasNext;
            }

            /// <inheritdoc />
            public async ValueTask DisposeAsync()
            {
                try
                {
                    await _source.DisposeAsync().ConfigureAwait(false);
                }
                finally
                {
                    await DisposeScopeAsync().ConfigureAwait(false);
                }
            }

            private ValueTask DisposeScopeAsync()
            {
                if (_resourceScopeDisposed)
                {
                    return ValueTask.CompletedTask;
                }

                _resourceScopeDisposed = true;
                return _resourceScope.DisposeAsync();
            }
        }
    }
}
