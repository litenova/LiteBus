using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;
using Microsoft.Extensions.Logging;

namespace LiteBus.Outbox.DomainEvents;

/// <summary>
///     Publishes the domain events one mediation recorded for in-process publication after its unit of work commits.
/// </summary>
/// <remarks>
///     <para>
///         Registered as a scoped <see cref="IUnitOfWorkCommitListener" /> when collected domain event staging is
///         enabled. The command and query unit-of-work completion handlers call it after
///         <see cref="IUnitOfWork.CommitAsync" /> returns, and a command batch calls it once after its single commit.
///     </para>
///     <para>
///         Each recorded event publishes as a root mediation with the cause recorded when it was staged. A mediation
///         that recorded nothing drains an empty buffer and never touches the event mediator.
///     </para>
/// </remarks>
internal sealed class DomainEventInProcessPublishListener : IUnitOfWorkCommitListener
{
    private readonly IServiceProvider _serviceProvider;

    private readonly StagedInProcessDomainEvents _staged;

    public DomainEventInProcessPublishListener(StagedInProcessDomainEvents staged, IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(staged);
        ArgumentNullException.ThrowIfNull(serviceProvider);

        _staged = staged;
        _serviceProvider = serviceProvider;
    }

    /// <inheritdoc />
    public async Task OnCommittedAsync(CancellationToken cancellationToken = default)
    {
        if (_staged.IsEmpty)
        {
            return;
        }

        var mediator = _serviceProvider.GetService(typeof(IEventMediator)) as IEventMediator;

        if (mediator is null)
        {
            throw new InvalidOperationException(
                "Recorded domain events cannot publish in process because no IEventMediator is registered. " +
                "Call AddEvents before collecting domain events that publish in process.");
        }

        var staged = _staged.Drain();
        var logger = _serviceProvider.GetService(typeof(ILogger<DomainEventInProcessPublishListener>)) as ILogger;

        await DomainEventInProcessPublisher.PublishAsync(mediator, staged, cancellationToken, logger).ConfigureAwait(false);
    }
}
