using System.Data;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.Marten;
using LiteBus.Storage.IntegrationTests.PostgreSql;
using LiteBus.Storage.Testing;
using Marten;

namespace LiteBus.Storage.IntegrationTests.Marten;

/// <summary>
///     Runs the shared projection store contracts against the real Marten runner on PostgreSQL, plus the
///     composite-key and version-conflict cases only a real document store proves.
/// </summary>
public sealed class MartenProjectionIntegrationTests : ProjectionStoreContractTests, IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    /// <summary>
    ///     The document stores created for test cases, disposed after each test.
    /// </summary>
    private readonly List<IDocumentStore> documentStores = [];

    /// <summary>
    ///     The shared PostgreSQL fixture that owns the test database.
    /// </summary>
    private readonly PostgreSqlFixture fixture;

    /// <summary>
    ///     The serializer the runners under test write read-model payloads with.
    /// </summary>
    private readonly IMessageSerializer serializer = new SystemTextJsonMessageSerializer();

    /// <summary>
    ///     The document store backing the runner created for the current test case.
    /// </summary>
    private IDocumentStore? currentStore;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MartenProjectionIntegrationTests" /> class.
    /// </summary>
    /// <param name="fixture">The shared PostgreSQL fixture.</param>
    public MartenProjectionIntegrationTests(PostgreSqlFixture fixture)
    {
        this.fixture = fixture;
        Skip.IfNot(fixture.IsAvailable, PostgreSqlFixture.DockerRequiredMessage);
    }

    /// <inheritdoc />
    protected override IProjectionTransactionRunner CreateRunner()
    {
        currentStore = DocumentStore.For(options =>
        {
            options.Connection(fixture.ConnectionString);
            options.DatabaseSchemaName = $"marten_projection_{Guid.NewGuid():N}";
        });

        documentStores.Add(currentStore);
        return new MartenProjectionTransactionRunner(currentStore, serializer);
    }

    /// <inheritdoc />
    protected override async Task<ContractReadModel?> LoadAsync(string key)
    {
        var rows = await LoadDocumentsAsync<ContractReadModel>().ConfigureAwait(false);
        return rows.SingleOrDefault(row => row.Key == key);
    }

    /// <summary>
    ///     Verifies tuple keys whose components shift a comma store two distinct documents.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task RunStatelessAsync_WithTupleKeysSharingCommaText_ShouldStoreTwoRows()
    {
        var runner = CreateRunner();

        ProjectionWrite<TupleRow, (string, string)>[] first =
        [
            new ProjectionWrite<TupleRow, (string, string)>.Upsert(("a, b", "c"), new TupleRow { First = "a, b", Second = "c", Name = "First" }),
        ];
        ProjectionWrite<TupleRow, (string, string)>[] second =
        [
            new ProjectionWrite<TupleRow, (string, string)>.Upsert(("a", "b, c"), new TupleRow { First = "a", Second = "b, c", Name = "Second" }),
        ];

        await runner.RunStatelessAsync<TupleRow, (string, string), ContractEvent>("contract-tuples", "event-1", first).ConfigureAwait(false);
        await runner.RunStatelessAsync<TupleRow, (string, string), ContractEvent>("contract-tuples", "event-2", second).ConfigureAwait(false);

        var rows = await LoadDocumentsAsync<TupleRow>().ConfigureAwait(false);
        rows.Should().HaveCount(2);
        rows.Select(row => row.Name).Should().BeEquivalentTo(["First", "Second"]);
    }

    /// <summary>
    ///     Verifies array keys with different contents store distinct documents instead of one collapsed row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task RunStatelessAsync_WithArrayKeys_ShouldStoreDistinctRows()
    {
        var runner = CreateRunner();

        ProjectionWrite<ArrayRow, object[]>[] first =
        [
            new ProjectionWrite<ArrayRow, object[]>.Upsert(["x", "y"], new ArrayRow { Name = "First" }),
        ];
        ProjectionWrite<ArrayRow, object[]>[] second =
        [
            new ProjectionWrite<ArrayRow, object[]>.Upsert(["z"], new ArrayRow { Name = "Second" }),
        ];

        await runner.RunStatelessAsync<ArrayRow, object[], ContractEvent>("contract-arrays", "event-1", first).ConfigureAwait(false);
        await runner.RunStatelessAsync<ArrayRow, object[], ContractEvent>("contract-arrays", "event-2", second).ConfigureAwait(false);

        var rows = await LoadDocumentsAsync<ArrayRow>().ConfigureAwait(false);
        rows.Should().HaveCount(2);
        rows.Select(row => row.Name).Should().BeEquivalentTo(["First", "Second"]);
    }

    /// <summary>
    ///     Verifies a stateful projection retries against a concurrent writer's committed row after a version conflict.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task RunStatefulAsync_WhenConcurrentWriterCommitsFirst_ShouldRetryAgainstWinnerRow()
    {
        var runner = CreateRunner();

        IReadOnlyList<ProjectionWrite<ContractReadModel, string>> seed =
        [
            new ProjectionWrite<ContractReadModel, string>.Upsert("customer-1", new ContractReadModel { Key = "customer-1", Name = "Ada", Total = 10, SourceVersion = 1 }),
        ];

        await runner.RunStatelessAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-seed", seed).ConfigureAwait(false);

        var projection = new CompetingWriterProjection(currentStore!, serializer);

        await runner.RunStatefulAsync<ContractReadModel, string, ContractEvent>(
            "contract-customers",
            "event-2",
            projection,
            new ContractEvent(["customer-1"], 5, 2)).ConfigureAwait(false);

        projection.ApplyCalls.Should().Be(2);
        var loaded = await LoadAsync("customer-1").ConfigureAwait(false);
        loaded!.Total.Should().Be(115);
    }

    /// <inheritdoc />
    public Task InitializeAsync()
    {
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        foreach (var documentStore in documentStores)
        {
            await documentStore.DisposeAsync().ConfigureAwait(false);
        }

        documentStores.Clear();
    }

    /// <summary>
    ///     Loads every stored row of one read-model type from the current test case store.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model type to load.</typeparam>
    /// <returns>The deserialized rows.</returns>
    private async Task<IReadOnlyList<TReadModel>> LoadDocumentsAsync<TReadModel>()
        where TReadModel : class
    {
        var typeName = typeof(TReadModel).AssemblyQualifiedName!;
        var session = currentStore!.QuerySession();

        await using (session.ConfigureAwait(false))
        {
            var documents = await session
                .Query<MartenProjectionDocument>()
                .Where(document => document.ReadModelType == typeName)
                .ToListAsync(CancellationToken.None)
                .ConfigureAwait(false);

            var rows = new List<TReadModel>(documents.Count);

            foreach (var document in documents)
            {
                var state = await serializer.DeserializeAsync(typeof(TReadModel), document.DataJson, CancellationToken.None).ConfigureAwait(false);
                rows.Add((TReadModel) state);
            }

            return rows;
        }
    }

    /// <summary>
    ///     The read-model row addressed by a two-component tuple key.
    /// </summary>
    private sealed class TupleRow
    {
        /// <summary>
        ///     Gets or sets the first tuple component.
        /// </summary>
        public string First { get; set; } = string.Empty;

        /// <summary>
        ///     Gets or sets the second tuple component.
        /// </summary>
        public string Second { get; set; } = string.Empty;

        /// <summary>
        ///     Gets or sets the display name stored on the row.
        /// </summary>
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>
    ///     The read-model row addressed by an array key.
    /// </summary>
    private sealed class ArrayRow
    {
        /// <summary>
        ///     Gets or sets the display name stored on the row.
        /// </summary>
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>
    ///     A stateful projection whose first apply commits a competing write to the same row through a second session.
    /// </summary>
    private sealed class CompetingWriterProjection : IStatefulProjection<ContractReadModel, string, ContractEvent>
    {
        /// <summary>
        ///     The document store the competing write commits through.
        /// </summary>
        private readonly IDocumentStore store;

        /// <summary>
        ///     The serializer the competing write uses for its payload.
        /// </summary>
        private readonly IMessageSerializer serializer;

        /// <summary>
        ///     Initializes a new instance of the <see cref="CompetingWriterProjection" /> class.
        /// </summary>
        /// <param name="store">The document store the competing write commits through.</param>
        /// <param name="serializer">The serializer the competing write uses for its payload.</param>
        public CompetingWriterProjection(IDocumentStore store, IMessageSerializer serializer)
        {
            this.store = store;
            this.serializer = serializer;
        }

        /// <summary>
        ///     Gets the number of apply calls this projection instance has served.
        /// </summary>
        public int ApplyCalls { get; private set; }

        /// <inheritdoc />
        public IReadOnlyList<string> KeysFor(ContractEvent message)
        {
            return message.Keys;
        }

        /// <inheritdoc />
        public ContractReadModel? Apply(string key, ContractReadModel? current, ContractEvent message)
        {
            ApplyCalls++;

            if (ApplyCalls == 1 && current is not null)
            {
                // The competing writer commits inside the loser's apply, so the loser's session version is stale
                // by commit time and the runner must retry against this row.
                Task.Run(async () =>
                {
                    var typeName = typeof(ContractReadModel).AssemblyQualifiedName!;
                    var session = store.LightweightSession(IsolationLevel.ReadCommitted);

                    await using (session.ConfigureAwait(false))
                    {
                        var documents = await session
                            .Query<MartenProjectionDocument>()
                            .Where(document => document.ReadModelType == typeName && document.KeyText == key)
                            .ToListAsync(CancellationToken.None)
                            .ConfigureAwait(false);
                        var document = documents.Single();
                        var row = (ContractReadModel) await serializer.DeserializeAsync(typeof(ContractReadModel), document.DataJson, CancellationToken.None).ConfigureAwait(false);
                        row.Total += 100;
                        document.DataJson = await serializer.SerializeAsync(row, CancellationToken.None).ConfigureAwait(false);
                        session.Update(document);
                        await session.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                }).GetAwaiter().GetResult();
            }

            return new ContractReadModel
            {
                Key = key,
                Name = current?.Name ?? "Created",
                Total = (current?.Total ?? 0) + message.Amount,
                SourceVersion = message.Version,
            };
        }
    }
}
