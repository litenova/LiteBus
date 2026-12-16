using Amazon.SQS.Model;
using LiteBus.Transport.AwsSqs;

namespace LiteBus.Transport.UnitTests.AwsSqs;

/// <summary>
///     Verifies SQS requeue visibility and poll backoff calculations.
/// </summary>
public sealed class SqsRequeueBackoffTests
{
    /// <summary>
    ///     Verifies requeue visibility honors <c>ApproximateReceiveCount</c> for exponential backoff.
    /// </summary>
    [Fact]
    public void ComputeRequeueVisibilityTimeout_shouldHonorReceiveCount()
    {
        var message = new Message
        {
            Attributes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ApproximateReceiveCount"] = "3"
            }
        };

        var timeout = SqsRequeueBackoff.ComputeRequeueVisibilityTimeout(
            message,
            new AwsSqsTransportOptions
            {
                RequeueVisibilityTimeoutSeconds = 10,
                RequeueBackoffMultiplier = 2.0,
                MaxRequeueVisibilityTimeoutSeconds = 900
            });

        timeout.Should().Be(40);
    }

    /// <summary>
    ///     Verifies requeue visibility tolerates a null attribute dictionary as a first delivery.
    /// </summary>
    [Fact]
    public void ComputeRequeueVisibilityTimeout_WithNullAttributes_ShouldUseBaseTimeout()
    {
        var message = new Message
        {
            Attributes = null!
        };

        var timeout = SqsRequeueBackoff.ComputeRequeueVisibilityTimeout(
            message,
            new AwsSqsTransportOptions
            {
                RequeueVisibilityTimeoutSeconds = 10,
                RequeueBackoffMultiplier = 2.0,
                MaxRequeueVisibilityTimeoutSeconds = 900
            });

        timeout.Should().Be(10);
    }

    /// <summary>
    ///     Verifies poll backoff increases with consecutive full-batch failures.
    /// </summary>
    [Fact]
    public void ComputePollBackoff_shouldIncreaseWithBatchFailures()
    {
        var options = new AwsSqsTransportOptions
        {
            PollBackoffInitial = TimeSpan.FromMilliseconds(500),
            PollBackoffMultiplier = 2.0,
            PollBackoffMax = TimeSpan.FromSeconds(30)
        };

        var first = SqsRequeueBackoff.ComputePollBackoff(1, options);
        var second = SqsRequeueBackoff.ComputePollBackoff(2, options);

        first.Should().Be(TimeSpan.FromMilliseconds(500));
        second.Should().Be(TimeSpan.FromSeconds(1));
    }

    /// <summary>
    ///     Verifies poll backoff caps at the configured maximum instead of overflowing after many failures.
    /// </summary>
    [Fact]
    public void ComputePollBackoff_WithManyConsecutiveFailures_ShouldCapAtMaximum()
    {
        var options = new AwsSqsTransportOptions
        {
            PollBackoffInitial = TimeSpan.FromMilliseconds(500),
            PollBackoffMultiplier = 2.0,
            PollBackoffMax = TimeSpan.FromSeconds(30)
        };

        var delay = SqsRequeueBackoff.ComputePollBackoff(100, options);

        delay.Should().Be(TimeSpan.FromSeconds(30));
    }
}
