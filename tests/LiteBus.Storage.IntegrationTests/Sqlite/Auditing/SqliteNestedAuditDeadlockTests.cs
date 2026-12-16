using LiteBus.Auditing;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Linking;
using LiteBus.Auditing.Storage.Sqlite;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Queries;
using LiteBus.Queries.Abstractions;
using LiteBus.Runtime.Extensions.Microsoft.DependencyInjection;
using LiteBus.Storage.IntegrationTests.Sqlite.Commands;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Auditing;

/// <summary>
///     Verifies that nested child-scope audit writes share an active outer <see cref="SqliteUnitOfWork" />
///     without deadlocking on SQLite's single-writer lock and that <see cref="SqliteConnectionFactory.AcquireWriteGateAsync" />
///     coordinates with concurrent <see cref="SqliteConnectionFactory.ExecuteWriteAsync" /> callers.
/// </summary>
public sealed class SqliteNestedAuditDeadlockTests
{
    /// <summary>
    ///     Baseline UTC-second timestamp used for deterministic audit test records.
    /// </summary>
    private static readonly DateTimeOffset BaseTime = DateTimeOffset.FromUnixTimeSeconds(
        DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    /// <summary>
    ///     Verifies that a succeeded nested-scope audit write inside an active <see cref="SqliteUnitOfWork" />
    ///     enlists on the outer transaction without deadlocking and records its segment on the outer scope.
    /// </summary>
    /// <returns>A task that completes when all assertions succeed.</returns>
    [Fact]
    public async Task NestedScope_WhenSucceededAuditWritesInsideOuterUnitOfWork_ShouldCommitAtomicallyWithoutDeadlock()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = new SqliteConnectionFactory(
                database.ConnectionString,
                new SqlitePragmaOptions
                {
                    JournalMode = SqliteJournalMode.Wal,
                    BusyTimeoutMs = 500,
                    EnableInProcessWriteGate = true
                });
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var provider = BuildProvider(factory);
                await using (provider.ConfigureAwait(false))
                {
                    var record = CreateRecord("nested-succeeded", AuditOutcome.Succeeded, "tenant-a");

                    using var outerScope = provider.CreateScope();
                    var outerUow = outerScope.ServiceProvider.GetRequiredService<SqliteUnitOfWork>();
                    var outerSegments = outerScope.ServiceProvider.GetRequiredService<AuditStagedSegments>();
                    var store = outerScope.ServiceProvider.GetRequiredService<IAuditChainStore<SqliteAuditRecord>>();

                    await outerUow.BeginAsync().ConfigureAwait(false);

                    using (var innerScope = provider.CreateScope())
                    {
                        var innerTrail = innerScope.ServiceProvider.GetRequiredService<IAuditTrail>();
                        var innerSegments = innerScope.ServiceProvider.GetRequiredService<AuditStagedSegments>();

                        await innerTrail.WriteAsync(record).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

                        innerSegments.IsEmpty.Should().BeTrue();
                        outerSegments.IsEmpty.Should().BeFalse();
                    }

                    // Inside the active ambient transaction, the enlisted store sees the staged row.
                    (await FindUnlinkedAsync(store, record).ConfigureAwait(false)).Should().NotBeNull();

                    // Before outer commit, no record is committed to an independent reader connection yet.
                    using (var readerConnection = new SqliteConnection(database.ConnectionString))
                    {
                        await readerConnection.OpenAsync().ConfigureAwait(false);
                        using var countCommand = readerConnection.CreateCommand();
                        countCommand.CommandText = $"SELECT COUNT(*) FROM {options.TableName};";
                        Convert.ToInt64(await countCommand.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture)
                            .Should().Be(0L);
                    }

                    await outerUow.CommitAsync().ConfigureAwait(false);

                    var stored = await FindUnlinkedAsync(store, record).ConfigureAwait(false);
                    stored.Should().NotBeNull();
                    stored!.Id.Should().Be(record.Id);
                    stored.Outcome.Should().Be(AuditOutcome.Succeeded);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that a denied nested-scope audit write inside an active <see cref="SqliteUnitOfWork" />
    ///     defers until after outer rollback and persists out of band without deadlocking.
    /// </summary>
    /// <returns>A task that completes when both rollback and caught-commit paths persist the denial.</returns>
    [Fact]
    public async Task NestedScope_WhenDeniedAuditWritesInsideOuterUnitOfWork_ShouldPersistAfterRollbackOrCommitWithoutDeadlock()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = new SqliteConnectionFactory(
                database.ConnectionString,
                new SqlitePragmaOptions
                {
                    JournalMode = SqliteJournalMode.Wal,
                    BusyTimeoutMs = 500,
                    EnableInProcessWriteGate = true
                });
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var provider = BuildProvider(factory);
                await using (provider.ConfigureAwait(false))
                {
                    var rollbackDenied = CreateRecord("nested-denied-rollback", AuditOutcome.Denied, "tenant-a");
                    using (var outerScope = provider.CreateScope())
                    {
                        var outerUow = outerScope.ServiceProvider.GetRequiredService<SqliteUnitOfWork>();
                        await outerUow.BeginAsync().ConfigureAwait(false);

                        using (var innerScope = provider.CreateScope())
                        {
                            var innerTrail = innerScope.ServiceProvider.GetRequiredService<IAuditTrail>();
                            await innerTrail.WriteAsync(rollbackDenied).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                        }

                        await outerUow.RollbackAsync().ConfigureAwait(false);
                    }

                    var commitDenied = CreateRecord("nested-denied-commit", AuditOutcome.Denied, "tenant-a");
                    using (var outerScope = provider.CreateScope())
                    {
                        var outerUow = outerScope.ServiceProvider.GetRequiredService<SqliteUnitOfWork>();
                        await outerUow.BeginAsync().ConfigureAwait(false);

                        using (var innerScope = provider.CreateScope())
                        {
                            var innerTrail = innerScope.ServiceProvider.GetRequiredService<IAuditTrail>();
                            await innerTrail.WriteAsync(commitDenied).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                        }

                        await outerUow.CommitAsync().ConfigureAwait(false);
                    }

                    using var verifyScope = provider.CreateScope();
                    var store = verifyScope.ServiceProvider.GetRequiredService<IAuditChainStore<SqliteAuditRecord>>();

                    var storedAfterRollback = await FindUnlinkedAsync(store, rollbackDenied).ConfigureAwait(false);
                    storedAfterRollback.Should().NotBeNull();
                    storedAfterRollback!.Outcome.Should().Be(AuditOutcome.Denied);

                    var storedAfterCommit = await FindUnlinkedAsync(store, commitDenied).ConfigureAwait(false);
                    storedAfterCommit.Should().NotBeNull();
                    storedAfterCommit!.Outcome.Should().Be(AuditOutcome.Denied);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that an audited command mediated via <see cref="ICommandMediator" /> with
    ///     <see cref="SqliteUnitOfWork" /> can dispatch an audited query via <see cref="IQueryMediator" />
    ///     without deadlocking and persists audit records for both the outer command and inner query.
    /// </summary>
    /// <returns>A task that completes when both mediated audit records are verified.</returns>
    [Fact]
    public async Task MediatedCommandWithNestedAuditedQuery_ShouldCompleteWithoutDeadlock()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = new SqliteConnectionFactory(
                database.ConnectionString,
                new SqlitePragmaOptions
                {
                    JournalMode = SqliteJournalMode.Wal,
                    BusyTimeoutMs = 500,
                    EnableInProcessWriteGate = true
                });
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var services = new ServiceCollection();
                services.AddSingleton(factory);
                services.AddLiteBus(liteBus =>
                {
                    liteBus.AddMessaging(_ => { });
                    liteBus.AddCommands(commands =>
                    {
                        commands.UseUnitOfWork<SqliteUnitOfWork>();
                        commands.Register<OuterCommandHandler>();
                    });
                    liteBus.AddQueries(queries =>
                    {
                        queries.Register<InnerQueryHandler>();
                    });
                    liteBus.AddAuditing(auditing => auditing
                        .UseSqliteStore(sqlite =>
                        {
                            sqlite.UseConnectionFactory(factory);
                            sqlite.DisableSchemaInitialization();
                        })
                        .Capture(AuditCapture.WithChange())
                        .UseHashChain(_ => { })
                        .ForCommands()
                        .ForQueries()
                        .RequireRecord());
                });
                services.AddScoped<SqliteUnitOfWork>(static sp =>
                    new SqliteUnitOfWork(sp.GetRequiredService<SqliteConnectionFactory>(), sp));
                services.AddScoped<ISqliteTransactionProvider>(static sp =>
                    sp.GetRequiredService<SqliteUnitOfWork>());

                var provider = services.BuildServiceProvider();
                await using (provider.ConfigureAwait(false))
                {
                    using var scope = provider.CreateScope();
                    var commands = scope.ServiceProvider.GetRequiredService<ICommandMediator>();
                    var result = await commands
                        .SendAsync(new OuterCommand("probe-value"))
                        .WaitAsync(TimeSpan.FromSeconds(5))
                        .ConfigureAwait(false);

                    result.Should().Be("echo:probe-value");

                    var recordCount = await database
                        .ExecuteScalarAsync($"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)};")
                        .ConfigureAwait(false);
                    Convert.ToInt64(recordCount, System.Globalization.CultureInfo.InvariantCulture)
                        .Should().Be(2);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that holding the factory write gate blocks concurrent <see cref="SqliteConnectionFactory.ExecuteWriteAsync{T}" />
    ///     writes until the gate is disposed rather than colliding on SQLite locks.
    /// </summary>
    /// <returns>A task that completes when coordinated writes complete cleanly.</returns>
    [Fact]
    public async Task AcquireWriteGateAsync_ShouldSerializeWithExecuteWriteAsync()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            await database.ExecuteNonQueryAsync("CREATE TABLE IF NOT EXISTS write_gate_probe (id INTEGER PRIMARY KEY, val TEXT NOT NULL);")
                .ConfigureAwait(false);

            var factory = new SqliteConnectionFactory(
                database.ConnectionString,
                new SqlitePragmaOptions
                {
                    JournalMode = SqliteJournalMode.Wal,
                    BusyTimeoutMs = 0,
                    MaxRetryAttempts = 0,
                    EnableInProcessWriteGate = true
                });
            await using (factory.ConfigureAwait(false))
            {
                var gate = await factory.AcquireWriteGateAsync().ConfigureAwait(false);
                gate.Should().NotBeNull();

                var concurrentEntered = false;
                var concurrentTask = Task.Run(async () =>
                {
                    await factory.ExecuteWriteAsync(async (conn, tx, ct) =>
                    {
                        Volatile.Write(ref concurrentEntered, true);
                        using var cmd = conn.CreateCommand();
                        cmd.Transaction = tx;
                        cmd.CommandText = "INSERT INTO write_gate_probe (id, val) VALUES (1, 'ok');";
                        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }).ConfigureAwait(false);
                });

                await Task.Delay(120).ConfigureAwait(false);
                Volatile.Read(ref concurrentEntered).Should().BeFalse();

                gate!.Dispose();
                await concurrentTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                Volatile.Read(ref concurrentEntered).Should().BeTrue();
            }
        }
    }

    /// <summary>
    ///     Builds a service provider with SQLite auditing and scoped <see cref="SqliteUnitOfWork" /> registered.
    /// </summary>
    private static ServiceProvider BuildProvider(SqliteConnectionFactory factory)
    {
        var services = new ServiceCollection();
        services.AddLiteBus(liteBus =>
        {
            liteBus.AddMessaging(_ => { });
            liteBus.AddAuditing(auditing => auditing
                .UseSqliteStore(sqlite =>
                {
                    sqlite.UseConnectionFactory(factory);
                    sqlite.DisableSchemaInitialization();
                })
                .Capture(AuditCapture.WithChange())
                .UseHashChain(_ => { })
                .ForQueries()
                .RequireRecord());
        });
        services.AddScoped<SqliteUnitOfWork>(sp => new SqliteUnitOfWork(factory, sp));
        services.AddScoped<ISqliteTransactionProvider>(static sp => sp.GetRequiredService<SqliteUnitOfWork>());
        return services.BuildServiceProvider();
    }

    /// <summary>
    ///     Creates a deterministic audit record for nested transaction tests.
    /// </summary>
    private static AuditRecord CreateRecord(string action, AuditOutcome outcome, string tenantId)
    {
        return new AuditRecord
        {
            Id = Guid.NewGuid(),
            Action = action,
            Actor = new AuditActor
            {
                Id = "actor-" + action,
                Kind = AuditActor.UserKind,
                DisplayName = "display-" + action
            },
            Outcome = outcome,
            OccurredAt = BaseTime,
            Category = "orders",
            TargetKind = "order",
            TargetId = "target-" + action,
            TenantId = tenantId
        };
    }

    /// <summary>
    ///     Finds a staged unlinked audit document matching <paramref name="record" />.
    /// </summary>
    private static async Task<SqliteAuditRecord?> FindUnlinkedAsync(
        IAuditChainStore<SqliteAuditRecord> store,
        AuditRecord record)
    {
        var segment = new SqliteAuditRecordSegmenter().SegmentOf(new SqliteAuditRecord
        {
            Category = record.Category,
            TenantId = record.TenantId,
            OccurredAt = record.OccurredAt
        });

        var items = new List<SqliteAuditRecord>();
        await foreach (var item in store.ListUnlinkedAsync(segment, null, CancellationToken.None).ConfigureAwait(false))
        {
            items.Add(item);
        }

        return items.SingleOrDefault(document => document.Id == record.Id);
    }

    /// <summary>
    ///     Test command that executes an inner audited query inside its active transaction.
    /// </summary>
    [Audited("orders.outer-command", Category = "orders", TargetKind = "order")]
    private sealed record OuterCommand(string Value) : ICommand<string>;

    /// <summary>
    ///     Test query dispatched from inside <see cref="OuterCommandHandler" />.
    /// </summary>
    [Audited("orders.inner-query", Category = "orders", TargetKind = "order")]
    private sealed record InnerQuery(string Value) : IQuery<string>;

    /// <summary>
    ///     Handles <see cref="OuterCommand" /> by dispatching <see cref="InnerQuery" /> through <see cref="IQueryMediator" />.
    /// </summary>
    private sealed class OuterCommandHandler : ICommandHandler<OuterCommand, string>
    {
        /// <summary>
        ///     The query mediator used to send the nested query.
        /// </summary>
        private readonly IQueryMediator _queries;

        /// <summary>
        ///     Initializes a new instance of the <see cref="OuterCommandHandler" /> class.
        /// </summary>
        /// <param name="queries">The query mediator.</param>
        public OuterCommandHandler(IQueryMediator queries)
        {
            _queries = queries;
        }

        /// <inheritdoc />
        public Task<string> HandleAsync(OuterCommand message, CancellationToken cancellationToken = default)
        {
            return _queries.QueryAsync(new InnerQuery(message.Value), cancellationToken: cancellationToken);
        }
    }

    /// <summary>
    ///     Handles <see cref="InnerQuery" />.
    /// </summary>
    private sealed class InnerQueryHandler : IQueryHandler<InnerQuery, string>
    {
        /// <inheritdoc />
        public Task<string> HandleAsync(InnerQuery message, CancellationToken cancellationToken = default)
        {
            return Task.FromResult("echo:" + message.Value);
        }
    }
}
