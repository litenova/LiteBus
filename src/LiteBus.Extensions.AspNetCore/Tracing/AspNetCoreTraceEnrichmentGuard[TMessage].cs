using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using Microsoft.AspNetCore.Http;

namespace LiteBus.Extensions.AspNetCore;

/// <summary>
///     Copies the current request's correlation identifier and the mediation tenant onto the execution context of every
///     mediation, so the audit trail and staged outbox envelopes carry them without an application guard.
/// </summary>
/// <typeparam name="TMessage">The type of message this guard runs for.</typeparam>
/// <remarks>
///     <para>
///         Audit capture and the audit record writer read <see cref="MessageTraceContextKeys.CorrelationId" /> and
///         <see cref="MessageTraceContextKeys.TenantId" /> from the execution-context items, the idempotency key
///         resolver scopes a stored key by the tenant item, and outbox staging reads the correlation item from the
///         ambient execution context. This guard writes those items once for every mediation, so an application no
///         longer registers an <see cref="IMessageGuard{TMessage}" /> of its own that reads
///         <see cref="AmbientExecutionContext.Current" />.
///     </para>
///     <para>
///         The correlation identifier is the request's <see cref="HttpContext.TraceIdentifier" />, which ASP.NET Core
///         already logs and echoes per request, so a trace id in a log line and the id on an audit record agree. A
///         mediation that runs outside a request, such as work a background loop starts, receives a version 7
///         identifier instead, so every mediation still has one to record.
///     </para>
///     <para>
///         The tenant is the tenant of the mediation's <see cref="IExecutionContext.Identity" />, not a claim read
///         again here. That keeps one home for tenant resolution: register
///         <see cref="ExecutionIdentityServiceCollectionExtensions.AddLiteBusExecutionIdentity" /> so the identity
///         provider reads the request claims. A mediation outside a tenant records no tenant rather than a guessed one,
///         and the outbox reads the tenant from the same identity when it stages an envelope.
///     </para>
///     <para>
///         The guard always allows, and it never overwrites a value another stage supplied. A durable dispatcher that
///         restores a stored correlation identifier, or mediation settings that carry an explicit tenant, keep their
///         values. Guards run before the pre-handler and main-handler stages, so the items are present when audit
///         capture and outbox staging read them. The guard sits at <see cref="HandlerPriorities.ReservedFloor" />, below
///         the authorization and tenancy guards, so a refusal those guards produce is recorded against the request that
///         caused it.
///     </para>
/// </remarks>
[HandlerPriority(HandlerPriorities.ReservedFloor)]
public sealed class AspNetCoreTraceEnrichmentGuard<TMessage> : IMessageGuard<TMessage>
    where TMessage : notnull
{
    /// <summary>
    ///     The execution context of the mediation in flight, which receives the trace items.
    /// </summary>
    private readonly IExecutionContext _executionContext;

    /// <summary>
    ///     Provides the current HTTP request, or <see langword="null" /> when the mediation runs outside one.
    /// </summary>
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AspNetCoreTraceEnrichmentGuard{TMessage}" /> class.
    /// </summary>
    /// <param name="executionContext">The execution context of the mediation in flight, which receives the trace items.</param>
    /// <param name="httpContextAccessor">
    ///     Provides the current HTTP request, or <see langword="null" /> when the mediation runs outside one.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="executionContext" /> or <paramref name="httpContextAccessor" /> is <see langword="null" />.
    /// </exception>
    public AspNetCoreTraceEnrichmentGuard(
        IExecutionContext executionContext,
        IHttpContextAccessor httpContextAccessor)
    {
        ArgumentNullException.ThrowIfNull(executionContext);
        ArgumentNullException.ThrowIfNull(httpContextAccessor);

        _executionContext = executionContext;
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>
    ///     Writes the correlation identifier and the tenant of the mediation onto its execution context, and allows
    ///     the message.
    /// </summary>
    /// <param name="message">The message being mediated.</param>
    /// <param name="cancellationToken">The cancellation token supplied to the mediation operation.</param>
    /// <returns>The verdict that allows the message.</returns>
    /// <remarks>
    ///     The trace metadata is an observation, so the verdict is always <see cref="Verdict.Allow" />. Each item is
    ///     written only when the context carries no usable value for it, which leaves an identifier a durable
    ///     dispatcher restored intact.
    /// </remarks>
    public Task<Verdict> DecideAsync(TMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        WriteIfMissing(MessageTraceContextKeys.CorrelationId, ResolveCorrelationId());
        WriteIfMissing(MessageTraceContextKeys.TenantId, _executionContext.Identity.TenantId);

        return Task.FromResult(Verdict.Allow);
    }

    /// <summary>
    ///     Resolves the correlation identifier for the mediation.
    /// </summary>
    /// <returns>
    ///     The current request's trace identifier, or a version 7 identifier when no request or no trace identifier is
    ///     available.
    /// </returns>
    private string ResolveCorrelationId()
    {
        var traceIdentifier = _httpContextAccessor.HttpContext?.TraceIdentifier;

        return string.IsNullOrWhiteSpace(traceIdentifier)
            ? Guid.CreateVersion7().ToString()
            : traceIdentifier;
    }

    /// <summary>
    ///     Writes one trace item unless the execution context already carries a usable value for it.
    /// </summary>
    /// <param name="key">The execution-context item key to write.</param>
    /// <param name="value">The value to write, or <see langword="null" /> when the mediation has none to supply.</param>
    /// <remarks>
    ///     A mediation that supplies no value, such as one running outside a tenant, leaves the item absent rather than
    ///     recording a blank one, so a reader cannot mistake an unknown value for an empty identifier.
    /// </remarks>
    private void WriteIfMissing(string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (_executionContext.Items.TryGetValue(key, out var existing) &&
            existing is string text &&
            !string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        _executionContext.Items[key] = value;
    }
}
