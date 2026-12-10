using LiteBus.Commands.Recurring;
using LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;
using LiteBus.Storage.Testing;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Recurring;

/// <summary>
///     Runs the shared recurring lease contracts against the Entity Framework Core adapter with file-backed SQLite WAL.
/// </summary>
public sealed class EfCoreRecurringCommandLeaseSqliteContractTests : RecurringCommandLeaseContractTests,
    IClassFixture<RecurringSqliteWalFixture>
{
    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly RecurringSqliteWalFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreRecurringCommandLeaseSqliteContractTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public EfCoreRecurringCommandLeaseSqliteContractTests(RecurringSqliteWalFixture fixture)
    {
        _fixture = fixture;
    }

    /// <inheritdoc />
    protected override IRecurringCommandLease CreateLease()
    {
        var options = RecurringSqliteWalFixture.StoreOptions();

        return new EfCoreRecurringCommandLease<IntegrationRecurringDbContext>(
            token => Task.FromResult(_fixture.CreateContext(options)),
            options);
    }

    /// <inheritdoc />
    protected override async Task ExpireLeaseAsync(string leaseName, CancellationToken cancellationToken)
    {
        var context = _fixture.CreateContext();
        await using (context.ConfigureAwait(false))
        {
            await context.RecurringLeases
                .Where(lease => lease.LeaseName == leaseName)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(lease => lease.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-5))
                        .SetProperty(lease => lease.RenewedAt, DateTimeOffset.UtcNow.AddMinutes(-5)),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override async Task WaitForLeaseRenewalAsync(string leaseName, CancellationToken cancellationToken)
    {
        var context = _fixture.CreateContext();
        await using (context.ConfigureAwait(false))
        {
            var initial = await context.RecurringLeases
                .AsNoTracking()
                .Where(lease => lease.LeaseName == leaseName)
                .Select(lease => lease.RenewedAt)
                .SingleAsync(cancellationToken)
                .ConfigureAwait(false);

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);

            try
            {
                while (!linked.IsCancellationRequested)
                {
                    var renewedAt = await context.RecurringLeases
                        .AsNoTracking()
                        .Where(lease => lease.LeaseName == leaseName)
                        .Select(lease => lease.RenewedAt)
                        .SingleOrDefaultAsync(linked.Token)
                        .ConfigureAwait(false);

                    if (renewedAt > initial)
                    {
                        return;
                    }

                    await Task.Delay(100, linked.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested &&
                                                     !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"Lease '{leaseName}' was not renewed within 30 seconds.");
            }

            throw new TimeoutException($"Lease '{leaseName}' was not renewed within 30 seconds.");
        }
    }
}
