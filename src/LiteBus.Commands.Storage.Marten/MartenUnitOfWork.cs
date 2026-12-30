using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using Marten;

namespace LiteBus.Commands.Storage.Marten;

/// <summary>
///     Commits the scoped Marten document session as the mediation unit of work.
/// </summary>
/// <remarks>
///     <para>
///         Registered through <c>UseMartenUnitOfWork</c> as the scoped <see cref="IUnitOfWork" />. The completion
///         handler calls <see cref="CommitAsync" /> only when the mediation completed successfully, at
///         <see cref="HandlerPriorities.UnitOfWork" />. A denied, invalid, failed, or cancelled mediation disposes
///         the session without saving.
///     </para>
///     <para>
///         The application registers Marten itself with <c>AddMarten</c>, which supplies the scoped
///         <see cref="IDocumentSession" /> this instance commits.
///     </para>
/// </remarks>
public sealed class MartenUnitOfWork : IUnitOfWork
{
    private readonly IDocumentSession _session;

    /// <summary>
    ///     Commits the scoped document session the handler staged documents on.
    /// </summary>
    /// <param name="session">Scoped document session committed by this unit of work.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session" /> is <see langword="null" />.</exception>
    public MartenUnitOfWork(IDocumentSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    /// <inheritdoc />
    public Task CommitAsync(CancellationToken cancellationToken = default)
    {
        return _session.SaveChangesAsync(cancellationToken);
    }
}
