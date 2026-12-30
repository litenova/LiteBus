using System;
using System.Threading;
using Confluent.Kafka;

namespace LiteBus.Transport.Kafka;

/// <summary>
///     Owns the shared Kafka producer and flushes it once at shutdown.
/// </summary>
/// <remarks>
///     Registered as a singleton by <see cref="KafkaTransportModule" />. <see cref="KafkaPublisher" /> resolves this
///     owner instead of owning the producer, so dispatch-scope teardown never flushes the shared producer.
/// </remarks>
internal sealed class KafkaProducerOwner : IDisposable
{
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(5);

    private readonly IProducer<string, byte[]> _producer;

    private int _disposed;

    public KafkaProducerOwner(KafkaTransportOptions options)
        : this(BuildProducerConfig(options))
    {
    }

    internal KafkaProducerOwner(ProducerConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _producer = new ProducerBuilder<string, byte[]>(config).Build();
    }

    public IProducer<string, byte[]> Producer => _producer;

    internal bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    internal static ProducerConfig BuildProducerConfig(KafkaTransportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var config = new ProducerConfig
        {
            BootstrapServers = options.BootstrapServers,
            ClientId = options.ClientId,
            Acks = Acks.All,
        };

        if (options.MessageTimeoutMs is not null)
        {
            config.MessageTimeoutMs = options.MessageTimeoutMs.Value;
        }

        if (options.SocketTimeoutMs is not null)
        {
            config.SocketTimeoutMs = options.SocketTimeoutMs.Value;
        }

        if (options.MessageSendMaxRetries is not null)
        {
            config.MessageSendMaxRetries = options.MessageSendMaxRetries.Value;
        }

        return config;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _producer.Flush(FlushTimeout);
        }
        finally
        {
            _producer.Dispose();
        }
    }
}
