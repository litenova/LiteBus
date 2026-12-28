using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Storage.InMemory;
using LiteBus.Messaging.Abstractions.Processing;

namespace LiteBus.Testing;

/// <summary>
///     Forces lease renewal to fail for one message while dispatch is in progress, so the lease expires
///     mid-dispatch.
/// </summary>
public sealed class ChaosLeaseExpiryFixture
{
    private readonly InMemoryInboxStore _inner;

    private readonly Guid _targetMessageId;

    /// <summary>
    ///     Creates a fixture over <paramref name="inner" /> that fails lease renewal for <paramref name="targetMessageId" />.
    /// </summary>
    /// <param name="inner">The backing in-memory store that owns envelope state.</param>
    /// <param name="targetMessageId">The message identifier whose lease should expire mid-dispatch.</param>
    /// <exception cref="ArgumentNullException"><paramref name="inner" /> is <see langword="null" />.</exception>
    public ChaosLeaseExpiryFixture(InMemoryInboxStore inner, Guid targetMessageId)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
        _targetMessageId = targetMessageId;
    }

    /// <summary>
    ///     Creates a lease store that forces lease renewal to fail for the target message.
    /// </summary>
    /// <returns>The chaos lease store.</returns>
    public IInboxLeaseStore CreateLeaseStore()
    {
        return new ChaosLeaseStore(_inner, _targetMessageId);
    }

    /// <summary>
    ///     Lease store that reports renewal failure for one message to simulate lease loss mid-dispatch.
    /// </summary>
    private sealed class ChaosLeaseStore : IInboxLeaseStore
    {
        private readonly InMemoryInboxStore _inner;

        private readonly Guid _targetMessageId;

        /// <summary>
        ///     Creates a lease store over <paramref name="inner" /> that reports renewal failure for <paramref name="targetMessageId" />.
        /// </summary>
        /// <param name="inner">The backing store used for leasing operations.</param>
        /// <param name="targetMessageId">The message whose lease renewal should fail.</param>
        /// <exception cref="ArgumentNullException"><paramref name="inner" /> is <see langword="null" />.</exception>
        public ChaosLeaseStore(InMemoryInboxStore inner, Guid targetMessageId)
        {
            ArgumentNullException.ThrowIfNull(inner);
            _inner = inner;
            _targetMessageId = targetMessageId;
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<InboxEnvelope>> LeasePendingAsync(
            InboxLeaseRequest request,
            CancellationToken cancellationToken = default)
        {
            return _inner.LeasePendingAsync(request, cancellationToken);
        }

        /// <inheritdoc />
        public Task<bool> RenewLeaseAsync(
            LeaseRenewalRequest request,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            if (request.MessageId == _targetMessageId)
            {
                return Task.FromResult(false);
            }

            return _inner.RenewLeaseAsync(request, cancellationToken);
        }

        /// <inheritdoc />
        public Task<bool> ReleaseLeaseAsync(
            LeaseReleaseRequest request,
            CancellationToken cancellationToken = default)
        {
            return _inner.ReleaseLeaseAsync(request, cancellationToken);
        }
    }
}
