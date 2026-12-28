using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Extensions.AspNetCore;

/// <summary>
///     Hands the idempotency key the HTTP endpoint carried to the idempotency shortcut.
/// </summary>
/// <remarks>
///     <para>
///         Runs in the guard stage, before the shortcut stage: reads the entry
///         <see cref="CommandMediationSettingsExtensions" /> wrote into the mediation settings items and stores it
///         as a <see cref="SuppliedIdempotencyKey" /> in the execution-context data store the shortcut resolves.
///         Always allows. A mediation that carries no key passes through untouched, and a key another stage already
///         supplied is left alone.
///     </para>
///     <para>
///         Indirect guards run before command-specific direct guards, so the header key is already present when a
///         direct guard runs. A command-specific guard that derives its own key keeps precedence only when it
///         overwrites unconditionally with <see cref="IHandleContextData.Set{T}(T)" />.
///     </para>
/// </remarks>
/// <example>
///     Register the guard once on the command module, alongside the endpoint filter:
///     <code><![CDATA[
/// commands.Register<IdempotencyKeyGuard>();
/// ]]></code>
/// </example>
public sealed class IdempotencyKeyGuard : ICommandGuard<ICommand>
{
    private readonly IExecutionContext _executionContext;

    /// <summary>
    ///     Creates a guard that hands the endpoint idempotency key to the idempotency shortcut.
    /// </summary>
    /// <param name="executionContext">The execution context of the mediation in flight.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="executionContext" /> is <see langword="null" />.
    /// </exception>
    public IdempotencyKeyGuard(IExecutionContext executionContext)
    {
        ArgumentNullException.ThrowIfNull(executionContext);
        _executionContext = executionContext;
    }

    /// <inheritdoc />
    public Task<Verdict> DecideAsync(ICommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (!_executionContext.Data.Contains<SuppliedIdempotencyKey>() &&
            _executionContext.Items.TryGetValue(IdempotencyKeyItemKeys.MediationItem, out var value) &&
            value is SuppliedIdempotencyKey supplied)
        {
            _executionContext.Data.Set(supplied);
        }

        return Task.FromResult(Verdict.Allow);
    }
}
