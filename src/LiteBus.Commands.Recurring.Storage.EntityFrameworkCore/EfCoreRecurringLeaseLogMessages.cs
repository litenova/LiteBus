using System;
using Microsoft.Extensions.Logging;

namespace LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;

/// <summary>
///     High-performance Entity Framework Core recurring lease log messages.
/// </summary>
internal static class EfCoreRecurringLeaseLogMessages
{
    private static readonly Action<ILogger, string, string, Exception?> LeaseRenewalStolenMessage =
        LoggerMessage.Define<string, string>(
            LogLevel.Warning,
            new EventId(2120, nameof(LeaseRenewalStolen)),
            "The recurring lease '{LeaseName}' is no longer held by '{Holder}'; another holder took it. Renewal stopped and the lease row is left alone.");

    private static readonly Action<ILogger, string, Exception> LeaseRenewalFailedMessage =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(2121, nameof(LeaseRenewalFailed)),
            "Renewing the recurring lease '{LeaseName}' failed. Renewal stopped; the lease expires on the database clock.");

    internal static void LeaseRenewalStolen(ILogger logger, string leaseName, string holder)
    {
        LeaseRenewalStolenMessage(logger, leaseName, holder, null);
    }

    internal static void LeaseRenewalFailed(ILogger logger, string leaseName, Exception exception)
    {
        LeaseRenewalFailedMessage(logger, leaseName, exception);
    }
}
