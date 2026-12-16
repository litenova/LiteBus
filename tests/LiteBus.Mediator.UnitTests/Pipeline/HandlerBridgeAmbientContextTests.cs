using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Mediator.UnitTests.Pipeline;

/// <summary>
///     Verifies that the default handler bridges call the asynchronous handler with the current execution context
///     token when one is current, and with <see cref="CancellationToken.None" /> when none is current instead of
///     failing because no context is set.
/// </summary>
[Collection("Sequential")]
public sealed class HandlerBridgeAmbientContextTests
{
    /// <summary>
    ///     Verifies that the void handler bridge uses no token when no execution context is current.
    /// </summary>
    [Fact]
    public async Task The_void_handler_bridge_uses_no_token_when_no_context_is_current()
    {
        var handler = new VoidBridgeHandler();

        AmbientExecutionContext.ResetForTesting();

        try
        {
            AmbientExecutionContext.HasCurrent.Should().BeFalse();

            await ((IMessageHandler<BridgeMessage, Task>) handler).Handle(new BridgeMessage()).ConfigureAwait(false);

            handler.Ran.Should().BeTrue();
            handler.ReceivedToken.Should().Be(CancellationToken.None);
        }
        finally
        {
            AmbientExecutionContext.ResetForTesting();
        }
    }

    /// <summary>
    ///     Verifies that the result handler bridge uses no token when no execution context is current.
    /// </summary>
    [Fact]
    public async Task The_result_handler_bridge_uses_no_token_when_no_context_is_current()
    {
        var handler = new ResultBridgeHandler();

        AmbientExecutionContext.ResetForTesting();

        try
        {
            AmbientExecutionContext.HasCurrent.Should().BeFalse();

            var result = await ((IMessageHandler<BridgeMessage, Task<int>>) handler)
                .Handle(new BridgeMessage()).ConfigureAwait(false);

            result.Should().Be(42);
            handler.ReceivedToken.Should().Be(CancellationToken.None);
        }
        finally
        {
            AmbientExecutionContext.ResetForTesting();
        }
    }

    /// <summary>
    ///     Verifies that the stream handler bridge uses no token when no execution context is current.
    /// </summary>
    [Fact]
    public async Task The_stream_handler_bridge_uses_no_token_when_no_context_is_current()
    {
        var handler = new StreamBridgeHandler();

        AmbientExecutionContext.ResetForTesting();

        try
        {
            AmbientExecutionContext.HasCurrent.Should().BeFalse();

            var items = new List<int>();

            await foreach (var item in ((IMessageHandler<BridgeMessage, IAsyncEnumerable<int>>) handler)
                               .Handle(new BridgeMessage()).ConfigureAwait(false))
            {
                items.Add(item);
            }

            items.Should().Equal(1);
            handler.ReceivedToken.Should().Be(CancellationToken.None);
        }
        finally
        {
            AmbientExecutionContext.ResetForTesting();
        }
    }

    /// <summary>
    ///     Verifies that the void handler bridge uses the token of the current execution context.
    /// </summary>
    [Fact]
    public async Task The_void_handler_bridge_uses_the_current_context_token()
    {
        using var source = new CancellationTokenSource();
        var handler = new VoidBridgeHandler();

        AmbientExecutionContext.ResetForTesting();

        try
        {
            using (AmbientExecutionContext.CreateScope(new BridgeExecutionContext(source.Token)))
            {
                await ((IMessageHandler<BridgeMessage, Task>) handler).Handle(new BridgeMessage())
                    .ConfigureAwait(false);
            }

            handler.Ran.Should().BeTrue();
            handler.ReceivedToken.Should().Be(source.Token);
        }
        finally
        {
            AmbientExecutionContext.ResetForTesting();
        }
    }

    /// <summary>
    ///     Verifies that the result handler bridge uses the token of the current execution context.
    /// </summary>
    [Fact]
    public async Task The_result_handler_bridge_uses_the_current_context_token()
    {
        using var source = new CancellationTokenSource();
        var handler = new ResultBridgeHandler();

        AmbientExecutionContext.ResetForTesting();

        try
        {
            using (AmbientExecutionContext.CreateScope(new BridgeExecutionContext(source.Token)))
            {
                var result = await ((IMessageHandler<BridgeMessage, Task<int>>) handler)
                    .Handle(new BridgeMessage()).ConfigureAwait(false);

                result.Should().Be(42);
            }

            handler.ReceivedToken.Should().Be(source.Token);
        }
        finally
        {
            AmbientExecutionContext.ResetForTesting();
        }
    }

    /// <summary>
    ///     Verifies that the stream handler bridge uses the token of the current execution context.
    /// </summary>
    [Fact]
    public async Task The_stream_handler_bridge_uses_the_current_context_token()
    {
        using var source = new CancellationTokenSource();
        var handler = new StreamBridgeHandler();

        AmbientExecutionContext.ResetForTesting();

        try
        {
            using (AmbientExecutionContext.CreateScope(new BridgeExecutionContext(source.Token)))
            {
                var items = new List<int>();

                await foreach (var item in ((IMessageHandler<BridgeMessage, IAsyncEnumerable<int>>) handler)
                                   .Handle(new BridgeMessage()).ConfigureAwait(false))
                {
                    items.Add(item);
                }

                items.Should().Equal(1);
            }

            handler.ReceivedToken.Should().Be(source.Token);
        }
        finally
        {
            AmbientExecutionContext.ResetForTesting();
        }
    }

    private sealed class BridgeMessage
    {
    }

    private sealed class VoidBridgeHandler : IAsyncMessageHandler<BridgeMessage>
    {
        public bool Ran { get; private set; }

        public CancellationToken ReceivedToken { get; private set; }

        public Task HandleAsync(BridgeMessage message, CancellationToken cancellationToken = default)
        {
            Ran = true;
            ReceivedToken = cancellationToken;
            return Task.CompletedTask;
        }
    }

    private sealed class ResultBridgeHandler : IAsyncMessageHandler<BridgeMessage, int>
    {
        public CancellationToken ReceivedToken { get; private set; }

        public Task<int> HandleAsync(BridgeMessage message, CancellationToken cancellationToken = default)
        {
            ReceivedToken = cancellationToken;
            return Task.FromResult(42);
        }
    }

    private sealed class StreamBridgeHandler : IStreamMessageHandler<BridgeMessage, int>
    {
        public CancellationToken ReceivedToken { get; private set; }

        public async IAsyncEnumerable<int> StreamAsync(
            BridgeMessage message,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            ReceivedToken = cancellationToken;
            await Task.CompletedTask.ConfigureAwait(false);
            yield return 1;
        }
    }

    private sealed class BridgeExecutionContext : IExecutionContext
    {
        public BridgeExecutionContext(CancellationToken cancellationToken)
        {
            CancellationToken = cancellationToken;
        }

        public CancellationToken CancellationToken { get; }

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
