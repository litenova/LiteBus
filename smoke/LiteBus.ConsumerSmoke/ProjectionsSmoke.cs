using LiteBus.Messaging;
using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.EntityFrameworkCore;
using LiteBus.Projections.Storage.Marten;
using LiteBus.Storage.EntityFrameworkCore;
using Marten;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LiteBus.ConsumerSmoke;

/// <summary>
///     Runs one stateless projection sequence against the Entity Framework Core runner and the Marten runner on
///     PostgreSQL: an upsert, a redelivery of the same event, and a delete followed by an insert for one key.
/// </summary>
internal static class ProjectionsSmoke
{
    /// <summary>
    ///     The schema holding the Entity Framework Core projection tables for this scenario.
    /// </summary>
    private const string EfSchema = "litebus_smoke_projection_pg";

    /// <summary>
    ///     Runs the projection scenarios on PostgreSQL.
    /// </summary>
    /// <param name="connectionString">The PostgreSQL connection string.</param>
    /// <returns>A task that completes when the scenario has passed.</returns>
    internal static async Task RunAsync(string connectionString)
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var efOptions = new EntityFrameworkCoreProjectionStoreOptions { SchemaName = EfSchema };

        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            using var command = connection.CreateCommand();
            command.CommandText = $"DROP SCHEMA IF EXISTS {EfSchema} CASCADE; CREATE SCHEMA {EfSchema};";
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        await using (var context = CreateContext(connectionString))
        {
            var script = context.Database.GenerateCreateScript();
            await context.Database.ExecuteSqlRawAsync(script).ConfigureAwait(false);
        }

        var efRunner = new EfCoreProjectionTransactionRunner<SmokeProjectionDbContext>(
            _ => Task.FromResult(CreateContext(connectionString)),
            efOptions);
        await RunSequenceAsync(
            efRunner,
            $"smoke-customers-ef-{Guid.NewGuid():N}",
            async () =>
            {
                await using var context = CreateContext(connectionString);
                return await context.Rows.FindAsync("customer-1").ConfigureAwait(false);
            }).ConfigureAwait(false);

        var documentStore = DocumentStore.For(options =>
        {
            options.Connection(connectionString);
            options.DatabaseSchemaName = $"litebus_smoke_proj_marten_{Guid.NewGuid():N}";
        });

        await using (documentStore.ConfigureAwait(false))
        {
            var martenRunner = new MartenProjectionTransactionRunner(documentStore, serializer);
            await RunSequenceAsync(
                martenRunner,
                $"smoke-customers-marten-{Guid.NewGuid():N}",
                async () =>
                {
                    await using var session = documentStore.QuerySession();
                    var documents = await Marten.QueryableExtensions.ToListAsync(
                            session
                                .Query<MartenProjectionDocument>()
                                .Where(document => document.ReadModelType == typeof(SmokeProjectionRow).AssemblyQualifiedName),
                            CancellationToken.None)
                        .ConfigureAwait(false);

                    foreach (var document in documents)
                    {
                        var row = (SmokeProjectionRow)await serializer
                            .DeserializeAsync(typeof(SmokeProjectionRow), document.DataJson)
                            .ConfigureAwait(false);
                        if (row.Key == "customer-1")
                        {
                            return row;
                        }
                    }

                    return null;
                }).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Applies the upsert, redelivery, and delete-then-insert sequence through one runner and checks each load.
    /// </summary>
    /// <param name="runner">The projection transaction runner under test.</param>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="loadAsync">Loads the stored row for the sequence key.</param>
    /// <returns>A task that completes when the sequence has passed.</returns>
    private static async Task RunSequenceAsync(
        IProjectionTransactionRunner runner,
        string projectionName,
        Func<Task<SmokeProjectionRow?>> loadAsync)
    {
        IReadOnlyList<ProjectionWrite<SmokeProjectionRow, string>> upsert =
        [
            new ProjectionWrite<SmokeProjectionRow, string>.Upsert("customer-1", Row("Ada", 10))
        ];
        await runner.RunStatelessAsync<SmokeProjectionRow, string, SmokeProjectionEvent>(
            projectionName, "smoke-event-1", upsert).ConfigureAwait(false);

        var loaded = await loadAsync().ConfigureAwait(false);
        Smoke.Expect(loaded is not null && loaded.Name == "Ada" && loaded.Total == 10, "the projection upsert persists");

        IReadOnlyList<ProjectionWrite<SmokeProjectionRow, string>> redelivery =
        [
            new ProjectionWrite<SmokeProjectionRow, string>.Upsert("customer-1", Row("Mallory", 99))
        ];
        await runner.RunStatelessAsync<SmokeProjectionRow, string, SmokeProjectionEvent>(
            projectionName, "smoke-event-1", redelivery).ConfigureAwait(false);

        var afterRedelivery = await loadAsync().ConfigureAwait(false);
        Smoke.Expect(afterRedelivery is not null && afterRedelivery.Name == "Ada", "a redelivered projection event is deduplicated");

        IReadOnlyList<ProjectionWrite<SmokeProjectionRow, string>> deleteThenInsert =
        [
            new ProjectionWrite<SmokeProjectionRow, string>.Delete("customer-1"),
            new ProjectionWrite<SmokeProjectionRow, string>.InsertIfAbsent("customer-1", Row("Grace", 20))
        ];
        await runner.RunStatelessAsync<SmokeProjectionRow, string, SmokeProjectionEvent>(
            projectionName, "smoke-event-2", deleteThenInsert).ConfigureAwait(false);

        var afterDeleteThenInsert = await loadAsync().ConfigureAwait(false);
        Smoke.Expect(
            afterDeleteThenInsert is not null && afterDeleteThenInsert.Name == "Grace" && afterDeleteThenInsert.Total == 20,
            "delete followed by insert stores the inserted row");
    }

    /// <summary>
    ///     Creates one projection read-model row for the sequence key.
    /// </summary>
    /// <param name="name">The row name.</param>
    /// <param name="total">The row total.</param>
    /// <returns>The read-model row.</returns>
    private static SmokeProjectionRow Row(string name, int total)
    {
        return new SmokeProjectionRow { Key = "customer-1", Name = name, Total = total, SourceVersion = 1 };
    }

    /// <summary>
    ///     Creates a context on the smoke database.
    /// </summary>
    /// <param name="connectionString">The PostgreSQL connection string.</param>
    /// <returns>A new context.</returns>
    private static SmokeProjectionDbContext CreateContext(string connectionString)
    {
        return new SmokeProjectionDbContext(
            new DbContextOptionsBuilder<SmokeProjectionDbContext>().UseNpgsql(connectionString).Options);
    }
}

/// <summary>
///     The read-model row the projection scenarios write.
/// </summary>
internal sealed class SmokeProjectionRow
{
    /// <summary>
    ///     Gets or sets the row key.
    /// </summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the row name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the row total.
    /// </summary>
    public int Total { get; set; }

    /// <summary>
    ///     Gets or sets the monotonic source version guarding the row.
    /// </summary>
    public long SourceVersion { get; set; }
}

/// <summary>
///     The source event type the projection scenarios apply.
/// </summary>
internal sealed record SmokeProjectionEvent(string Key);

/// <summary>
///     The application database context holding the projection read-model rows and deduplication markers.
/// </summary>
internal sealed class SmokeProjectionDbContext : DbContext, IProjectionDbContext
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="SmokeProjectionDbContext" /> class.
    /// </summary>
    /// <param name="options">The context options.</param>
    internal SmokeProjectionDbContext(DbContextOptions<SmokeProjectionDbContext> options)
        : base(options)
    {
    }

    /// <summary>
    ///     Gets the processed-event markers.
    /// </summary>
    public DbSet<ProjectionProcessedEventEntity> ProjectionProcessedEvents => Set<ProjectionProcessedEventEntity>();

    /// <summary>
    ///     Gets the projection read-model rows.
    /// </summary>
    public DbSet<SmokeProjectionRow> Rows => Set<SmokeProjectionRow>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.AddLiteBusProjectionModel(
            new EntityFrameworkCoreProjectionStoreOptions { SchemaName = "litebus_smoke_projection_pg" },
            EfCoreStorageProvider.PostgreSql);
        modelBuilder.Entity<SmokeProjectionRow>(entity =>
        {
            entity.ToTable("smoke_projection_rows", "litebus_smoke_projection_pg");
            entity.HasKey(row => row.Key);
        });
    }
}
