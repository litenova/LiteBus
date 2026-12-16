using System.Data;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Storage.Marten;
using Marten;

namespace LiteBus.Storage.UnitTests.Marten.Auditing;

/// <summary>
///     Verifies that <see cref="MartenAuditChainStore{TDocument}" /> rejects already-positioned documents across
///     both sequence and hash chain fields on <see cref="MartenAuditChainStore{TDocument}.StageAsync" /> and
///     <see cref="MartenAuditChainStore{TDocument}.StageOutOfBandAsync" /> without touching a database.
/// </summary>
public sealed class MartenAuditChainStoreStagingTests
{
    /// <summary>
    ///     Verifies that <see cref="MartenAuditChainStore{TDocument}.StageAsync" /> rejects a document that already
    ///     carries a sequence or any hash field.
    /// </summary>
    /// <param name="sequence">The sequence value to set on the document.</param>
    /// <param name="previousHash">The previous hash value to set on the document.</param>
    /// <param name="hash">The hash value to set on the document.</param>
    /// <param name="hashScheme">The hash scheme value to set on the document.</param>
    /// <returns>A task that completes when the exception is asserted.</returns>
    [Theory]
    [InlineData(1L, null, null, null)]
    [InlineData(0L, "prev-hash", null, null)]
    [InlineData(0L, null, "record-hash", null)]
    [InlineData(0L, null, null, "sha256-v1")]
    public async Task StageAsync_WhenDocumentCarriesChainField_ShouldThrow(
        long sequence,
        string? previousHash,
        string? hash,
        string? hashScheme)
    {
        var documentStore = CreateDocumentStore();
        await using var configuredDocumentStore = documentStore.ConfigureAwait(false);
        var session = documentStore.LightweightSession(IsolationLevel.ReadCommitted);
        await using (session.ConfigureAwait(false))
        {
            var store = new MartenAuditChainStore<MartenAuditRecord>(documentStore);
            var document = CreatePositionedDocument(sequence, previousHash, hash, hashScheme);

            var act = () => store.StageAsync(session, "orders/2026", document, CancellationToken.None).AsTask();

            await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
            session.PendingChanges.Updates().Should().BeEmpty();
        }
    }

    /// <summary>
    ///     Verifies that <see cref="MartenAuditChainStore{TDocument}.StageOutOfBandAsync" /> rejects a document that
    ///     already carries a sequence or any hash field.
    /// </summary>
    /// <param name="sequence">The sequence value to set on the document.</param>
    /// <param name="previousHash">The previous hash value to set on the document.</param>
    /// <param name="hash">The hash value to set on the document.</param>
    /// <param name="hashScheme">The hash scheme value to set on the document.</param>
    /// <returns>A task that completes when the exception is asserted.</returns>
    [Theory]
    [InlineData(1L, null, null, null)]
    [InlineData(0L, "prev-hash", null, null)]
    [InlineData(0L, null, "record-hash", null)]
    [InlineData(0L, null, null, "sha256-v1")]
    public async Task StageOutOfBandAsync_WhenDocumentCarriesChainField_ShouldThrow(
        long sequence,
        string? previousHash,
        string? hash,
        string? hashScheme)
    {
        var documentStore = CreateDocumentStore();
        await using var configuredDocumentStore = documentStore.ConfigureAwait(false);
        var store = new MartenAuditChainStore<MartenAuditRecord>(documentStore);
        var document = CreatePositionedDocument(sequence, previousHash, hash, hashScheme);

        var act = () => store.StageOutOfBandAsync("orders/2026", document, CancellationToken.None).AsTask();

        await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that <see cref="MartenAuditChainStore{TDocument}.StageAsync" /> accepts an unlinked document
    ///     with zero sequence and null hash fields and queues both the document and unlinked entry.
    /// </summary>
    /// <returns>A task that completes when the pending session changes are asserted.</returns>
    [Fact]
    public async Task StageAsync_WhenDocumentIsUnlinked_ShouldQueueDocumentAndUnlinkedEntry()
    {
        var documentStore = CreateDocumentStore();
        await using var configuredDocumentStore = documentStore.ConfigureAwait(false);
        var session = documentStore.LightweightSession(IsolationLevel.ReadCommitted);
        await using (session.ConfigureAwait(false))
        {
            var store = new MartenAuditChainStore<MartenAuditRecord>(documentStore);
            var document = CreatePositionedDocument(0L, null, null, null);

            await store.StageAsync(session, "orders/2026/tenant-a", document, CancellationToken.None)
                .ConfigureAwait(false);

            document.Segment.Should().Be("orders/2026/tenant-a");
            session.PendingChanges.Updates().Should().Contain(change => ReferenceEquals(change, document));
            session.PendingChanges.Updates().OfType<MartenAuditUnlinkedEntry>().Should().ContainSingle(
                entry => entry.Segment == "orders/2026/tenant-a" && entry.TenantId == "tenant-a");
        }
    }

    /// <summary>
    ///     Creates a Marten document store that opens sessions without dialing a database.
    /// </summary>
    /// <returns>The configured document store.</returns>
    private static DocumentStore CreateDocumentStore()
    {
        const string connectionString =
            "Host=localhost;Port=1;Database=marten_audit_staging_tests;Username=postgres;Password=postgres";

        return DocumentStore.For(options =>
        {
            options.Connection(connectionString);
        });
    }

    /// <summary>
    ///     Creates a <see cref="MartenAuditRecord" /> with explicit chain field values.
    /// </summary>
    /// <param name="sequence">The sequence number.</param>
    /// <param name="previousHash">The previous record hash.</param>
    /// <param name="hash">The record hash.</param>
    /// <param name="hashScheme">The hash scheme name.</param>
    /// <returns>The constructed record.</returns>
    private static MartenAuditRecord CreatePositionedDocument(
        long sequence,
        string? previousHash,
        string? hash,
        string? hashScheme)
    {
        return new MartenAuditRecord
        {
            Id = Guid.NewGuid(),
            Action = "orders.place-order",
            Outcome = AuditOutcome.Succeeded,
            OccurredAt = new DateTimeOffset(2026, 5, 4, 12, 0, 0, TimeSpan.Zero),
            Category = "orders",
            TenantId = "tenant-a",
            Sequence = sequence,
            PreviousHash = previousHash,
            Hash = hash,
            HashScheme = hashScheme
        };
    }
}
