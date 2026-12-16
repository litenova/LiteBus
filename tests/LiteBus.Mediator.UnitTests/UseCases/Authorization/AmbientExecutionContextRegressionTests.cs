using System;
using System.Collections.Generic;
using System.Threading;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Mediator.UnitTests.UseCases.Authorization;

/// <summary>
///     Regression tests for the ambient execution context scope null guard and out-of-order disposal.
/// </summary>
[Collection("Sequential")]
public sealed class AmbientExecutionContextRegressionTests
{
    /// <summary>
    ///     Verifies that creating a scope with a null context is rejected at the call site.
    /// </summary>
    [Fact]
    public void CreateScope_rejects_a_null_context()
    {
        var act = () => AmbientExecutionContext.CreateScope(null!);

        var exception = act.Should().Throw<ArgumentNullException>().Which;
        exception.ParamName.Should().Be("context");
    }

    /// <summary>
    ///     Verifies that disposing an outer scope first leaves the inner context current, and disposing the inner
    ///     scope afterwards does not resurrect the disposed outer context.
    /// </summary>
    [Fact]
    public void Out_of_order_dispose_leaves_the_inner_context_in_place()
    {
        AmbientExecutionContext.ResetForTesting();

        try
        {
            var outer = new RegressionExecutionContext();
            var inner = new RegressionExecutionContext();

            var outerScope = AmbientExecutionContext.CreateScope(outer);
            var innerScope = AmbientExecutionContext.CreateScope(inner);

            outerScope.Dispose();

            AmbientExecutionContext.Current.Should().BeSameAs(inner);

            innerScope.Dispose();

            AmbientExecutionContext.HasCurrent.Should().BeFalse();
        }
        finally
        {
            AmbientExecutionContext.ResetForTesting();
        }
    }

    /// <summary>
    ///     Verifies that after out-of-order disposal the inner scope restores the context that was current before
    ///     the disposed outer scope, not the disposed outer context.
    /// </summary>
    [Fact]
    public void Out_of_order_dispose_restores_the_context_before_the_disposed_scope()
    {
        AmbientExecutionContext.ResetForTesting();

        try
        {
            var before = new RegressionExecutionContext();
            var outer = new RegressionExecutionContext();
            var inner = new RegressionExecutionContext();

            var beforeScope = AmbientExecutionContext.CreateScope(before);
            var outerScope = AmbientExecutionContext.CreateScope(outer);
            var innerScope = AmbientExecutionContext.CreateScope(inner);

            outerScope.Dispose();
            innerScope.Dispose();

            AmbientExecutionContext.Current.Should().BeSameAs(before);

            beforeScope.Dispose();

            AmbientExecutionContext.HasCurrent.Should().BeFalse();
        }
        finally
        {
            AmbientExecutionContext.ResetForTesting();
        }
    }

    /// <summary>
    ///     Verifies that disposing a scope twice restores the previous context once and then has no effect.
    /// </summary>
    [Fact]
    public void Disposing_a_scope_twice_restores_the_previous_context_once()
    {
        AmbientExecutionContext.ResetForTesting();

        try
        {
            var probe = new RegressionExecutionContext();
            var scope = AmbientExecutionContext.CreateScope(probe);

            scope.Dispose();

            AmbientExecutionContext.HasCurrent.Should().BeFalse();

            scope.Dispose();

            AmbientExecutionContext.HasCurrent.Should().BeFalse();
        }
        finally
        {
            AmbientExecutionContext.ResetForTesting();
        }
    }

    /// <summary>
    ///     Verifies that a scope created inside a root scope restores no context when disposed, instead of leaking
    ///     the context of the scope that was current before the root scope cleared it.
    /// </summary>
    [Fact]
    public void Scope_created_inside_a_root_scope_restores_no_context_when_disposed()
    {
        AmbientExecutionContext.ResetForTesting();

        try
        {
            var outer = new RegressionExecutionContext();
            var root = new RegressionExecutionContext();

            using (AmbientExecutionContext.CreateScope(outer))
            {
                using (RootMediationScope.Begin())
                {
                    using (AmbientExecutionContext.CreateScope(root))
                    {
                        AmbientExecutionContext.Current.Should().BeSameAs(root);
                    }

                    AmbientExecutionContext.HasCurrent.Should().BeFalse();
                }

                AmbientExecutionContext.Current.Should().BeSameAs(outer);
            }

            AmbientExecutionContext.HasCurrent.Should().BeFalse();
        }
        finally
        {
            AmbientExecutionContext.ResetForTesting();
        }
    }

    /// <summary>
    ///     Verifies that a scope created after the current context was set directly restores that context when
    ///     disposed, instead of the context of the scope that was current before the direct set.
    /// </summary>
    [Fact]
    public void Scope_created_after_current_was_set_directly_restores_that_context_when_disposed()
    {
        AmbientExecutionContext.ResetForTesting();

        try
        {
            var outer = new RegressionExecutionContext();
            var direct = new RegressionExecutionContext();
            var inner = new RegressionExecutionContext();

            var outerScope = AmbientExecutionContext.CreateScope(outer);
            AmbientExecutionContext.Current = direct;
            var innerScope = AmbientExecutionContext.CreateScope(inner);

            AmbientExecutionContext.Current.Should().BeSameAs(inner);

            innerScope.Dispose();

            AmbientExecutionContext.Current.Should().BeSameAs(direct);

            outerScope.Dispose();
        }
        finally
        {
            AmbientExecutionContext.ResetForTesting();
        }
    }

    /// <summary>
    ///     Verifies that nested scopes installing the same context instance keep that instance current when the
    ///     outer scope is disposed first, and restore the context before the outer scope when the inner scope is
    ///     disposed.
    /// </summary>
    [Fact]
    public void Nested_scopes_with_the_same_context_keep_it_current_when_the_outer_disposes_first()
    {
        AmbientExecutionContext.ResetForTesting();

        try
        {
            var before = new RegressionExecutionContext();
            var shared = new RegressionExecutionContext();

            var beforeScope = AmbientExecutionContext.CreateScope(before);
            var outerScope = AmbientExecutionContext.CreateScope(shared);
            var innerScope = AmbientExecutionContext.CreateScope(shared);

            outerScope.Dispose();

            AmbientExecutionContext.Current.Should().BeSameAs(shared);

            innerScope.Dispose();

            AmbientExecutionContext.Current.Should().BeSameAs(before);

            beforeScope.Dispose();

            AmbientExecutionContext.HasCurrent.Should().BeFalse();
        }
        finally
        {
            AmbientExecutionContext.ResetForTesting();
        }
    }

    /// <summary>
    ///     Verifies that nested scopes installing the same context instance keep that instance current when the
    ///     inner scope is disposed first, and clear it when the outer scope is disposed.
    /// </summary>
    [Fact]
    public void Nested_scopes_with_the_same_context_keep_it_current_when_the_inner_disposes_first()
    {
        AmbientExecutionContext.ResetForTesting();

        try
        {
            var shared = new RegressionExecutionContext();

            var outerScope = AmbientExecutionContext.CreateScope(shared);
            var innerScope = AmbientExecutionContext.CreateScope(shared);

            innerScope.Dispose();

            AmbientExecutionContext.Current.Should().BeSameAs(shared);

            outerScope.Dispose();

            AmbientExecutionContext.HasCurrent.Should().BeFalse();
        }
        finally
        {
            AmbientExecutionContext.ResetForTesting();
        }
    }

    private sealed class RegressionExecutionContext : IExecutionContext
    {
        public CancellationToken CancellationToken => CancellationToken.None;

        public DateTimeOffset HandledAt { get; } = DateTimeOffset.UtcNow;

        public IDictionary<string, object> Items { get; } = new Dictionary<string, object>();

        public IHandleContextData Data { get; } = new HandleContextData();

        public IReadOnlyCollection<string> Tags { get; } = [];

        public object? MessageResult { get; set; }

        public bool PostHandlersSuppressed { get; private set; }

        public void SuppressPostHandlers()
        {
            PostHandlersSuppressed = true;
        }
    }
}
