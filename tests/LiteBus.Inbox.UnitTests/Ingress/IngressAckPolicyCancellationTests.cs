using System.Reflection;

namespace LiteBus.Inbox.UnitTests.Ingress;

/// <summary>
///     Verifies non-shutdown cancelled ingress acceptance requeues and shutdown cancellation discards instead of
///     settling the delivery.
/// </summary>
public sealed class IngressAckPolicyCancellationTests
{
    /// <summary>
    ///     Verifies a cancellation without a shutdown token requeues like an internal acceptance timeout.
    /// </summary>
    [Fact]
    public void ShouldRequeue_WhenAcceptanceTimedOut_ShouldReturnTrue()
    {
        IngressAckPolicy.ShouldRequeue(new OperationCanceledException("The accept timed out."), true).Should().BeTrue();
    }

    /// <summary>
    ///     Verifies a task cancellation without a shutdown token requeues like an internal acceptance timeout.
    /// </summary>
    [Fact]
    public void ShouldRequeue_WhenTaskTimedOut_ShouldReturnTrue()
    {
        IngressAckPolicy.ShouldRequeue(new TaskCanceledException("The accept timed out."), true).Should().BeTrue();
    }

    /// <summary>
    ///     Verifies a wrapped non-shutdown cancellation still requeues.
    /// </summary>
    [Fact]
    public void ShouldRequeue_WhenNonShutdownCancellationWasWrapped_ShouldReturnTrue()
    {
        var wrapped = new TargetInvocationException(new OperationCanceledException("The accept timed out."));

        IngressAckPolicy.ShouldRequeue(wrapped, true).Should().BeTrue();
    }

    /// <summary>
    ///     Verifies a cancellation carrying an unrelated cancelled token requeues when the delivery token is not
    ///     cancelled, because the carried token is an internal timeout source rather than host shutdown.
    /// </summary>
    [Fact]
    public void ShouldRequeue_WhenCancellationCarriesUnrelatedToken_ShouldReturnTrue()
    {
        using var timeoutSource = new CancellationTokenSource();
        timeoutSource.Cancel();
        var exception = new OperationCanceledException(timeoutSource.Token);

        IngressAckPolicy.ShouldRequeue(exception, true).Should().BeTrue();
    }

    /// <summary>
    ///     Verifies a cancellation requeues when the supplied delivery token has not been cancelled.
    /// </summary>
    [Fact]
    public void ShouldRequeue_WhenDeliveryTokenIsNotCancelled_ShouldReturnTrue()
    {
        using var deliverySource = new CancellationTokenSource();

        IngressAckPolicy.ShouldRequeue(
            new OperationCanceledException("The accept timed out."),
            true,
            deliverySource.Token).Should().BeTrue();
    }

    /// <summary>
    ///     Verifies a cancellation during host shutdown does not requeue through the acknowledgement policy.
    /// </summary>
    [Fact]
    public void ShouldRequeue_WhenDeliveryTokenIsCancelled_ShouldReturnFalse()
    {
        using var shutdownSource = new CancellationTokenSource();
        shutdownSource.Cancel();

        IngressAckPolicy.ShouldRequeue(
            new OperationCanceledException("The accept was cancelled."),
            true,
            shutdownSource.Token).Should().BeFalse();
    }

    /// <summary>
    ///     Verifies a wrapped shutdown cancellation does not requeue through the acknowledgement policy.
    /// </summary>
    [Fact]
    public void ShouldRequeue_WhenWrappedShutdownCancellation_ShouldReturnFalse()
    {
        using var shutdownSource = new CancellationTokenSource();
        shutdownSource.Cancel();
        var wrapped = new TargetInvocationException(new OperationCanceledException("The accept was cancelled."));

        IngressAckPolicy.ShouldRequeue(wrapped, true, shutdownSource.Token).Should().BeFalse();
    }

    /// <summary>
    ///     Verifies a non-shutdown cancellation discards when requeue on failure is disabled.
    /// </summary>
    [Fact]
    public void ShouldRequeue_WhenRequeueOnFailureFalseAndAcceptanceTimedOut_ShouldReturnFalse()
    {
        IngressAckPolicy.ShouldRequeue(new OperationCanceledException("The accept timed out."), false).Should().BeFalse();
    }

    /// <summary>
    ///     Verifies a null exception fails fast instead of being classified.
    /// </summary>
    [Fact]
    public void ShouldRequeue_WhenExceptionIsNull_ShouldThrow()
    {
        var act = () => IngressAckPolicy.ShouldRequeue(null!, true);

        act.Should().Throw<ArgumentNullException>();
    }
}
