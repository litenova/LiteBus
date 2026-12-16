using System.Reflection;
using LiteBus.Transport.Amqp;
using LiteBus.Transport.Abstractions;
using RabbitMQ.Client;

namespace LiteBus.Transport.UnitTests.Amqp;

/// <summary>
///     Verifies a cancelled connection probe releases the circuit breaker permit and automatic recovery is retained.
/// </summary>
public sealed class AmqpConnectionManagerCircuitTests
{
    /// <summary>
    ///     Verifies the attempt after a cancelled half-open probe is admitted instead of rejected.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task GetConnectionAsync_AfterCancelledHalfOpenProbe_ShouldAdmitNextAttempt()
    {
        var attempts = 0;

        // The first attempt fails and opens the circuit; every later attempt waits until it is cancelled, which is what
        // a broker that accepts the socket but never completes the handshake looks like to the client.
        async Task<IConnection> ConnectAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                throw new InvalidOperationException("broker refused the connection");
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException("unreachable");
        }

        var manager = new AmqpConnectionManager(
            new AmqpConnectionOptions
            {
                CircuitBreaker = new AmqpCircuitBreakerOptions
                {
                    FailureThreshold = 1,
                    BreakDuration = TimeSpan.FromMilliseconds(50)
                }
            },
            ConnectAsync);

        await using (manager.ConfigureAwait(false))
        {
            var refused = () => manager.GetConnectionAsync(CancellationToken.None);
            await refused.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

            // The open circuit rejects without calling the broker.
            var rejected = () => manager.GetConnectionAsync(CancellationToken.None);
            await rejected.Should().ThrowAsync<TransportCircuitBreakerOpenException>().ConfigureAwait(false);

            await Task.Delay(TimeSpan.FromMilliseconds(150)).ConfigureAwait(false);

            using (var probeCancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100)))
            {
                var probe = () => manager.GetConnectionAsync(probeCancellation.Token);
                await probe.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(150)).ConfigureAwait(false);

            using (var retryCancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100)))
            {
                // Without the probe-permit release this attempt throws TransportCircuitBreakerOpenException at once and
                // never reaches the connect step.
                var retry = () => manager.GetConnectionAsync(retryCancellation.Token);
                await retry.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
            }

            attempts.Should().Be(3);
        }
    }

    /// <summary>
    ///     Verifies a connection reported as not open during automatic recovery is retained and reused for channels.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task GetConnectionAsync_WhenConnectionIsRecovering_ShouldRetainSameConnection()
    {
        var attempts = 0;
        var connectionProxy = DispatchProxy.Create<IConnection, FakeConnectionProxy>();
        var fakeConnection = (FakeConnectionProxy) (object) connectionProxy;

        Task<IConnection> ConnectAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref attempts);
            return Task.FromResult<IConnection>(connectionProxy);
        }

        var manager = new AmqpConnectionManager(
            new AmqpConnectionOptions { AutomaticRecoveryEnabled = true },
            ConnectAsync);

        await using (manager.ConfigureAwait(false))
        {
            var first = await manager.GetConnectionAsync(CancellationToken.None).ConfigureAwait(false);
            fakeConnection.IsOpen = false;

            var second = await manager.GetConnectionAsync(CancellationToken.None).ConfigureAwait(false);

            second.Should().BeSameAs(first);
            attempts.Should().Be(1);
            fakeConnection.DisposeCount.Should().Be(0);

            var channel = await manager.CreateChannelAsync(CancellationToken.None).ConfigureAwait(false);

            channel.Should().NotBeNull();
            attempts.Should().Be(1);
            fakeConnection.DisposeCount.Should().Be(0);
            fakeConnection.CreateChannelCount.Should().Be(1);
        }
    }

    /// <summary>
    ///     Verifies a connection reported as not open without automatic recovery is disposed and replaced.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task GetConnectionAsync_WhenNotRecovering_ShouldDisposeAndReplaceClosedConnection()
    {
        var attempts = 0;
        var created = new List<FakeConnectionProxy>();

        Task<IConnection> ConnectAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref attempts);
            var proxy = DispatchProxy.Create<IConnection, FakeConnectionProxy>();
            created.Add((FakeConnectionProxy) (object) proxy);
            return Task.FromResult<IConnection>(proxy);
        }

        var manager = new AmqpConnectionManager(
            new AmqpConnectionOptions { AutomaticRecoveryEnabled = false },
            ConnectAsync);

        await using (manager.ConfigureAwait(false))
        {
            var first = await manager.GetConnectionAsync(CancellationToken.None).ConfigureAwait(false);
            created[0].IsOpen = false;

            var second = await manager.GetConnectionAsync(CancellationToken.None).ConfigureAwait(false);

            second.Should().NotBeSameAs(first);
            attempts.Should().Be(2);
            created[0].DisposeCount.Should().Be(1);
        }
    }

    /// <summary>
    ///     A connection stand-in with a controllable open state that tracks disposal and channel creation.
    /// </summary>
    // DispatchProxy.Create needs an unsealed proxy type.
    public class FakeConnectionProxy : DispatchProxy
    {
        /// <summary>
        ///     Gets or sets a value indicating whether the connection reports open.
        /// </summary>
        public bool IsOpen { get; set; } = true;

        /// <summary>
        ///     Gets the number of times this connection was disposed.
        /// </summary>
        public int DisposeCount { get; private set; }

        /// <summary>
        ///     Gets the number of channel creation calls observed on this connection.
        /// </summary>
        public int CreateChannelCount { get; private set; }

        /// <summary>
        ///     Intercepts connection calls made by the manager during connection and channel creation.
        /// </summary>
        /// <param name="targetMethod">The intercepted connection method.</param>
        /// <param name="args">The arguments passed to the connection method.</param>
        /// <returns>The stand-in result for the intercepted call.</returns>
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);

            switch (targetMethod.Name)
            {
                case "get_IsOpen":
                    return IsOpen;
                case "DisposeAsync":
                    DisposeCount++;
                    return default(ValueTask);
                case "Dispose":
                    DisposeCount++;
                    return null;
                case "CreateChannelAsync":
                    CreateChannelCount++;
                    var channel = DispatchProxy.Create<IChannel, AmqpConsumerTestHarness.FakeAmqpChannel>();
                    return Task.FromResult<IChannel>(channel);
                default:
                    return DefaultFor(targetMethod.ReturnType);
            }
        }

        private static object? DefaultFor(Type returnType)
        {
            if (returnType == typeof(void))
            {
                return null;
            }

            if (returnType == typeof(Task))
            {
                return Task.CompletedTask;
            }

            if (returnType == typeof(ValueTask))
            {
                return default(ValueTask);
            }

            if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var resultType = returnType.GetGenericArguments()[0];
                var fromResult = typeof(Task).GetMethod(nameof(Task.FromResult))!;
                var generic = fromResult.MakeGenericMethod(resultType);
                return generic.Invoke(null, [resultType.IsValueType ? Activator.CreateInstance(resultType) : null]);
            }

            if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(ValueTask<>))
            {
                return Activator.CreateInstance(returnType);
            }

            return returnType.IsValueType ? Activator.CreateInstance(returnType) : null;
        }
    }
}
