using System;

namespace LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core persistence model for one renewable recurring command single-flight lease row.
/// </summary>
public sealed class RecurringLeaseEntity
{
    /// <summary>
    ///     Gets or sets the unique lease name identifying the recurring loop.
    /// </summary>
    public string LeaseName { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the replica holder identity that currently owns the lease.
    /// </summary>
    public string Holder { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the UTC timestamp when the current holder acquired the lease.
    /// </summary>
    public DateTimeOffset AcquiredAt { get; set; }

    /// <summary>
    ///     Gets or sets the UTC timestamp when the lease expires if not renewed.
    /// </summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>
    ///     Gets or sets the UTC timestamp of the most recent acquisition or renewal.
    /// </summary>
    public DateTimeOffset RenewedAt { get; set; }
}
