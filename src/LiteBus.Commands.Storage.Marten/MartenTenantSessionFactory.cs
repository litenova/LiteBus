using System;
using System.Data;
using LiteBus.Messaging.Abstractions;
using Marten;

namespace LiteBus.Commands.Storage.Marten;

/// <summary>
///     Opens Marten sessions for the tenant the current mediation runs in.
/// </summary>
/// <remarks>
///     <para>
///         The factory reads the ambient execution identity and opens a lightweight session for its tenant.
///         Without an ambient mediation, or when the mediation runs outside any tenant, it opens a default
///         session instead. The caller owns the returned session and disposes it when done.
///     </para>
///     <para>
///         The application must configure Marten for conjoined tenancy, with
///         <c>options.Policies.AllDocumentsAreMultiTenanted()</c> and no separate-database tenancy source. On a
///         store without tenancy, opening a tenant session fails in Marten rather than filtering silently.
///     </para>
///     <para>
///         Returned sessions sit outside the mediation unit of work, so handlers use the factory for
///         tenant-filtered reads and keep writing through the scoped session the unit of work commits. The
///         factory holds no mutable state, so one singleton instance serves every mediation. Registered through
///         <see cref="CommandModuleBuilderMartenExtensions.UseMartenTenantSessions(CommandModuleBuilder)" />.
///     </para>
/// </remarks>
public sealed class MartenTenantSessionFactory
{
    private readonly IDocumentStore _documentStore;

    /// <summary>
    ///     Creates the factory over the application-owned document store that opens the tenant sessions.
    /// </summary>
    /// <param name="documentStore">Application-owned Marten document store that opens the sessions.</param>
    /// <exception cref="ArgumentNullException"><paramref name="documentStore" /> is <see langword="null" />.</exception>
    public MartenTenantSessionFactory(IDocumentStore documentStore)
    {
        ArgumentNullException.ThrowIfNull(documentStore);

        _documentStore = documentStore;
    }

    /// <summary>
    ///     Resolves the tenant the current mediation runs in.
    /// </summary>
    /// <returns>
    ///     The tenant identifier of the ambient execution identity, or <see langword="null" /> when no mediation is
    ///     ambient or the mediation runs outside any tenant.
    /// </returns>
    public static string? ResolveTenantId()
    {
        var identity = AmbientExecutionContext.GetCurrentOrDefault()?.Identity;

        return identity is { HasTenant: true } ? identity.TenantId : null;
    }

    /// <summary>
    ///     Opens a lightweight session for the ambient tenant, or a default session outside any tenant.
    /// </summary>
    /// <returns>The session the caller works through and disposes.</returns>
    /// <remarks>
    ///     The session is lightweight: no identity map and no automatic dirty checking, the same session the
    ///     idempotency store claims through.
    /// </remarks>
    public IDocumentSession OpenSession()
    {
        var tenantId = ResolveTenantId();

        return tenantId is null
            ? _documentStore.LightweightSession(IsolationLevel.ReadCommitted)
            : _documentStore.LightweightSession(tenantId, IsolationLevel.ReadCommitted);
    }

    /// <summary>
    ///     Opens a read-only query session for the ambient tenant, or a default session outside any tenant.
    /// </summary>
    /// <returns>The query session the caller reads through and disposes.</returns>
    public IQuerySession OpenQuerySession()
    {
        var tenantId = ResolveTenantId();

        return tenantId is null
            ? _documentStore.QuerySession()
            : _documentStore.QuerySession(tenantId);
    }
}
