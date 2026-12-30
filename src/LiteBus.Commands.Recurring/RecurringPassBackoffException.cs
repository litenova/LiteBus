using System;

namespace LiteBus.Commands.Recurring;

/// <summary>
///     Signals from a pass to <see cref="RecurringCommandLoop" /> that the pass ended without doing its work, has
///     already logged why, and the loop should wait <see cref="RecurringCommandHostOptions.ErrorBackoff" />.
/// </summary>
/// <remarks>
///     A recurring batch with failed items, or a tenant sweep with failed tenants, raises it after logging each
///     failure, so a command refused on every pass waits the error backoff instead of spinning, and the loop does not
///     log the failures a second time as faults.
/// </remarks>
internal sealed class RecurringPassBackoffException : Exception
{
    public RecurringPassBackoffException()
    {
    }

    public RecurringPassBackoffException(string message)
        : base(message)
    {
    }

    public RecurringPassBackoffException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
