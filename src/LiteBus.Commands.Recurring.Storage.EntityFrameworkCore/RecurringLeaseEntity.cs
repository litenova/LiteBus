using System;

namespace LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core persistence model for one renewable recurring command single-flight lease row.
/// </summary>
public sealed class RecurringLeaseEntity
{
    /// <summary>
    ///     Unique lease name identifying the recurring loop.
    /// </summary>
    public string LeaseName { get; set; } = string.Empty;

    /// <summary>
    ///     Replica holder identity that currently owns the lease.
    /// </summary>
    public string Holder { get; set; } = string.Empty;

    /// <summary>
    ///     UTC instant when the current holder acquired the lease.
    /// </summary>
    public DateTimeOffset AcquiredAt { get; set; }

    /// <summary>
    ///     UTC instant when the lease expires unless renewed.
    /// </summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>
    ///     UTC instant of the most recent acquisition or renewal.
    /// </summary>
    public DateTimeOffset RenewedAt { get; set; }
}
