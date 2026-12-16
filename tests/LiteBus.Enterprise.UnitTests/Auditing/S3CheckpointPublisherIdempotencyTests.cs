using System.Net;
using System.Reflection;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using AwesomeAssertions;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Anchors.S3;
using LiteBus.Runtime.Abstractions.Diagnostics;
using Microsoft.Extensions.Logging;

namespace LiteBus.Enterprise.UnitTests.Auditing;

/// <summary>
///     Verifies that S3 checkpoint publishing is write-once and diagnostic failures are logged.
/// </summary>
public sealed class S3CheckpointPublisherIdempotencyTests
{
    [Fact]
    public async Task Publishing_the_same_checkpoint_twice_succeeds_without_overwriting()
    {
        var client = DispatchProxy.Create<IAmazonS3, FakeAmazonS3>();
        var fake = (FakeAmazonS3) client;
        var publisher = new S3CheckpointPublisher(
            client,
            new S3CheckpointAnchorOptions { BucketName = "checkpoints" });
        var checkpoint = Checkpoint("hash-7");

        await publisher.PublishAsync(checkpoint, CancellationToken.None).ConfigureAwait(false);
        await publisher.PublishAsync(checkpoint, CancellationToken.None).ConfigureAwait(false);

        fake.Objects.Should().ContainSingle();
        fake.IfNoneMatchValues.Should().NotBeEmpty().And.OnlyContain(static value => value == "*");
    }

    [Fact]
    public async Task Publishing_a_different_checkpoint_under_a_stored_identifier_throws()
    {
        var client = DispatchProxy.Create<IAmazonS3, FakeAmazonS3>();
        var publisher = new S3CheckpointPublisher(
            client,
            new S3CheckpointAnchorOptions { BucketName = "checkpoints" });
        var checkpoint = Checkpoint("hash-7");

        await publisher.PublishAsync(checkpoint, CancellationToken.None).ConfigureAwait(false);

        var act = async () => await publisher
            .PublishAsync(checkpoint with { Hash = "hash-8" }, CancellationToken.None)
            .ConfigureAwait(false);

        await act.Should().ThrowAsync<S3CheckpointAnchorException>().ConfigureAwait(false);
    }

    [Fact]
    public async Task Diagnostic_check_logs_the_sdk_exception_without_exposing_it_in_the_result()
    {
        var client = DispatchProxy.Create<IAmazonS3, FakeAmazonS3>();
        var fake = (FakeAmazonS3) client;
        var failure = new AmazonS3Exception(
            "sdk detail that must stay out of the health result",
            ErrorType.Sender,
            "Forbidden",
            "request-id",
            HttpStatusCode.Forbidden);
        fake.HeadBucketFailure = failure;
        var logger = new CapturingLogger();
        var check = new S3CheckpointAnchorDiagnosticCheck(
            client,
            new S3CheckpointAnchorOptions { BucketName = "checkpoints" },
            logger);

        var result = await check.CheckAsync(CancellationToken.None).ConfigureAwait(false);

        result.Status.Should().Be(DiagnosticStatus.Unhealthy);
        result.Description.Should().NotContain("sdk detail");
        logger.Entries.Should().ContainSingle(entry =>
            entry.Level == LogLevel.Warning &&
            entry.Exception == failure &&
            entry.Message.Contains("checkpoints", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Builds a checkpoint covering sequence seven.
    /// </summary>
    /// <param name="hash">The checkpoint hash.</param>
    /// <returns>The checkpoint.</returns>
    private static AuditCheckpoint Checkpoint(string hash)
    {
        return new AuditCheckpoint(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "orders",
            7,
            7,
            hash,
            "sha256-v2",
            AuditCheckpointKind.Regular,
            new DateTimeOffset(2026, 11, 19, 12, 0, 0, TimeSpan.Zero));
    }

    /// <summary>
    ///     An in-memory S3 client double honouring the conditional write header.
    /// </summary>
#pragma warning disable CA1852 // DispatchProxy dynamically generates a subclass of the proxy type.
    private class FakeAmazonS3 : DispatchProxy
#pragma warning restore CA1852
    {
        /// <summary>
        ///     Gets the stored objects by key.
        /// </summary>
        public Dictionary<string, string> Objects { get; } = [];

        /// <summary>
        ///     Gets every conditional write header value seen.
        /// </summary>
        public List<string?> IfNoneMatchValues { get; } = [];

        /// <summary>
        ///     Gets or sets the failure the bucket head call throws.
        /// </summary>
        public Exception? HeadBucketFailure { get; set; }

        /// <summary>
        ///     Routes one client call to the in-memory store.
        /// </summary>
        /// <param name="targetMethod">The interface method called.</param>
        /// <param name="args">The call arguments.</param>
        /// <returns>The call result.</returns>
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            return targetMethod?.Name switch
            {
                nameof(IAmazonS3.HeadBucketAsync) => HeadBucket(),
                nameof(IAmazonS3.PutBucketAsync) => Task.FromResult(new PutBucketResponse()),
                nameof(IAmazonS3.PutObjectAsync) => PutObject((PutObjectRequest) args![0]!),
                nameof(IAmazonS3.GetObjectAsync) => GetObject((GetObjectRequest) args![0]!),
                _ => throw new NotSupportedException(targetMethod?.Name),
            };
        }

        /// <summary>
        ///     Answers a bucket head call, or throws the configured failure.
        /// </summary>
        /// <returns>The head bucket response.</returns>
        private Task<HeadBucketResponse> HeadBucket()
        {
            if (HeadBucketFailure is not null)
            {
                throw HeadBucketFailure;
            }

            return Task.FromResult(new HeadBucketResponse());
        }

        /// <summary>
        ///     Stores one object unless the conditional header forbids the write.
        /// </summary>
        /// <param name="request">The put request.</param>
        /// <returns>The put response.</returns>
        private Task<PutObjectResponse> PutObject(PutObjectRequest request)
        {
            IfNoneMatchValues.Add(request.IfNoneMatch);

            if (request.IfNoneMatch == "*" && Objects.ContainsKey(request.Key))
            {
                throw new AmazonS3Exception(
                    "The object already exists.",
                    ErrorType.Sender,
                    "PreconditionFailed",
                    "request-id",
                    HttpStatusCode.PreconditionFailed);
            }

            Objects[request.Key] = request.ContentBody;

            return Task.FromResult(new PutObjectResponse());
        }

        /// <summary>
        ///     Reads one stored object back.
        /// </summary>
        /// <param name="request">The get request.</param>
        /// <returns>The get response.</returns>
        private Task<GetObjectResponse> GetObject(GetObjectRequest request)
        {
            if (!Objects.TryGetValue(request.Key, out var content))
            {
                throw new AmazonS3Exception(
                    "The object does not exist.",
                    ErrorType.Sender,
                    "NoSuchKey",
                    "request-id",
                    HttpStatusCode.NotFound);
            }

            return Task.FromResult(new GetObjectResponse
            {
                ResponseStream = new MemoryStream(Encoding.UTF8.GetBytes(content)),
            });
        }
    }

    /// <summary>
    ///     A logger that records level, exception, and message of every entry.
    /// </summary>
    private sealed class CapturingLogger : ILogger<S3CheckpointAnchorDiagnosticCheck>
    {
        /// <summary>
        ///     Gets the recorded log entries.
        /// </summary>
        public List<(LogLevel Level, Exception? Exception, string Message)> Entries { get; } = [];

        /// <inheritdoc />
        IDisposable? ILogger.BeginScope<TState>(TState state)
        {
            return null;
        }

        /// <inheritdoc />
        bool ILogger.IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        /// <inheritdoc />
        void ILogger.Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, exception, formatter(state, exception)));
        }
    }
}
