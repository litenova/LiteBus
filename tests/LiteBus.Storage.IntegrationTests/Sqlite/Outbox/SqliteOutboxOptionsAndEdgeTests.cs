using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.Sqlite;
using LiteBus.Outbox.Storage.Sqlite.Exceptions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Outbox;

/// <summary>
///     Exercises SQLite outbox options, builders, module composition, schema bootstrap, and store edge cases.
/// </summary>
public sealed class SqliteOutboxOptionsAndEdgeTests : IClassFixture<SqliteOutboxTestFixture>
{
    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly SqliteOutboxTestFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteOutboxOptionsAndEdgeTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public SqliteOutboxOptionsAndEdgeTests(SqliteOutboxTestFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>
    ///     Verifies default outbox store options enable startup bootstrap against the default table.
    /// </summary>
    [Fact]
    public void StoreOptions_DefaultValues_ShouldExposeExpectedDefaults()
    {
        var options = new SqliteOutboxStoreOptions();

        Assert.Equal("litebus_outbox_messages", options.TableName);
        Assert.True(options.EnsureSchemaCreationOnStartup);
        Assert.True(options.ValidateSchemaCreationOnStartup);
        Assert.Null(options.TerminalRetention);
    }

    /// <summary>
    ///     Verifies with-expressions override the outbox table name and bootstrap flags.
    /// </summary>
    [Fact]
    public void StoreOptions_WithExpression_ShouldOverrideTableAndFlags()
    {
        var options = new SqliteOutboxStoreOptions
        {
            TableName = "custom_outbox",
            EnsureSchemaCreationOnStartup = false,
            ValidateSchemaCreationOnStartup = false,
            TerminalRetention = TimeSpan.FromDays(30)
        };

        Assert.Equal("custom_outbox", options.TableName);
        Assert.False(options.EnsureSchemaCreationOnStartup);
        Assert.False(options.ValidateSchemaCreationOnStartup);
        Assert.Equal(TimeSpan.FromDays(30), options.TerminalRetention);
    }

    /// <summary>
    ///     Verifies a fresh module builder exposes empty configuration with schema bootstrap enabled.
    /// </summary>
    [Fact]
    public void ModuleBuilder_Defaults_ShouldExposeExpectedState()
    {
        var builder = new SqliteOutboxModuleBuilder();

        Assert.Null(builder.ConnectionFactory);
        Assert.NotNull(builder.Options);
        Assert.Equal("litebus_outbox_messages", builder.Options.TableName);
        Assert.True(builder.EnableSchemaInitialization);
        Assert.False(builder.EnableAmbientTransactionProviderRegistration);
        Assert.Equal(SqliteTransactionalWriteMode.RequireActiveTransaction, builder.TransactionalWriteMode);
    }

    /// <summary>
    ///     Verifies disabling schema initialization returns the builder for chaining.
    /// </summary>
    [Fact]
    public void ModuleBuilder_DisableSchemaInitialization_ShouldClearFlag()
    {
        var builder = new SqliteOutboxModuleBuilder();

        var result = builder.DisableSchemaInitialization();

        Assert.Same(builder, result);
        Assert.False(builder.EnableSchemaInitialization);
    }

    /// <summary>
    ///     Verifies a null connection factory is rejected by the module builder.
    /// </summary>
    [Fact]
    public void ModuleBuilder_UseConnectionFactory_WhenNull_ShouldThrow()
    {
        var builder = new SqliteOutboxModuleBuilder();

        Assert.Throws<ArgumentNullException>(() => builder.UseConnectionFactory(null!));
    }

    /// <summary>
    ///     Verifies an application-owned factory is stored without transferring disposal ownership.
    /// </summary>
    [Fact]
    public void ModuleBuilder_UseConnectionFactory_ShouldStoreFactoryWithoutOwnership()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var builder = new SqliteOutboxModuleBuilder();

        var result = builder.UseConnectionFactory(factory);

        Assert.Same(builder, result);
        Assert.Same(factory, builder.ConnectionFactory);
    }

    /// <summary>
    ///     Verifies blank connection strings are rejected by the module builder.
    /// </summary>
    /// <param name="connectionString">The invalid connection string.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ModuleBuilder_UseConnectionString_WhenNullOrWhitespace_ShouldThrow(string? connectionString)
    {
        var builder = new SqliteOutboxModuleBuilder();

        Assert.ThrowsAny<ArgumentException>(() => builder.UseConnectionString(connectionString!));
    }

    /// <summary>
    ///     Verifies a connection string creates an owned factory on the module builder.
    /// </summary>
    [Fact]
    public void ModuleBuilder_UseConnectionString_ShouldCreateOwnedFactory()
    {
        var builder = new SqliteOutboxModuleBuilder();

        var result = builder.UseConnectionString("Data Source=:memory:");

        Assert.Same(builder, result);
        Assert.NotNull(builder.ConnectionFactory);
    }

    /// <summary>
    ///     Verifies a null connection is rejected by the module builder.
    /// </summary>
    [Fact]
    public async Task ModuleBuilder_UseConnection_WhenNull_ShouldThrow()
    {
        var builder = new SqliteOutboxModuleBuilder();

        Assert.Throws<ArgumentNullException>(() => builder.UseConnection(null!));
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies a caller-owned open connection is wrapped in an owned factory.
    /// </summary>
    [Fact]
    public async Task ModuleBuilder_UseConnection_ShouldCreateOwnedFactory()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync().ConfigureAwait(false);
        var builder = new SqliteOutboxModuleBuilder();

        var result = builder.UseConnection(connection);

        Assert.Same(builder, result);
        Assert.NotNull(builder.ConnectionFactory);
    }

    /// <summary>
    ///     Verifies null store options are rejected by the module builder.
    /// </summary>
    [Fact]
    public void ModuleBuilder_UseOptions_WhenNull_ShouldThrow()
    {
        var builder = new SqliteOutboxModuleBuilder();

        Assert.Throws<ArgumentNullException>(() => builder.UseOptions(null!));
    }

    /// <summary>
    ///     Verifies supplied store options replace the builder defaults.
    /// </summary>
    [Fact]
    public void ModuleBuilder_UseOptions_ShouldStoreOptions()
    {
        var builder = new SqliteOutboxModuleBuilder();
        var options = new SqliteOutboxStoreOptions { TableName = "builder_outbox" };

        var result = builder.UseOptions(options);

        Assert.Same(builder, result);
        Assert.Same(options, builder.Options);
    }

    /// <summary>
    ///     Verifies the startup ensure flag sets schema creation on a copy of the options.
    /// </summary>
    [Fact]
    public void ModuleBuilder_EnsureSchemaCreationOnStartup_ShouldSetFlag()
    {
        var builder = new SqliteOutboxModuleBuilder();

        var result = builder.EnsureSchemaCreationOnStartup();

        Assert.Same(builder, result);
        Assert.True(builder.Options.EnsureSchemaCreationOnStartup);
    }

    /// <summary>
    ///     Verifies ambient registration defaults to requiring an active transaction.
    /// </summary>
    [Fact]
    public void ModuleBuilder_EnableAmbientTransactionProvider_ShouldDefaultToRequireActiveTransaction()
    {
        var builder = new SqliteOutboxModuleBuilder();

        var result = builder.EnableAmbientTransactionProvider();

        Assert.Same(builder, result);
        Assert.True(builder.EnableAmbientTransactionProviderRegistration);
        Assert.Equal(SqliteTransactionalWriteMode.RequireActiveTransaction, builder.TransactionalWriteMode);
    }

    /// <summary>
    ///     Verifies the ambient registration honors an explicit immediate-commit write mode.
    /// </summary>
    [Fact]
    public void ModuleBuilder_EnableAmbientTransactionProvider_ShouldHonorExplicitMode()
    {
        var builder = new SqliteOutboxModuleBuilder();

        builder.EnableAmbientTransactionProvider(SqliteTransactionalWriteMode.AllowImmediateCommit);

        Assert.True(builder.EnableAmbientTransactionProviderRegistration);
        Assert.Equal(SqliteTransactionalWriteMode.AllowImmediateCommit, builder.TransactionalWriteMode);
    }

    /// <summary>
    ///     Verifies the action overload rejects a null outbox module builder.
    /// </summary>
    [Fact]
    public void UseSqliteStorage_Action_WhenBuilderNull_ShouldThrow()
    {
        OutboxModuleBuilder builder = null!;

        Assert.Throws<ArgumentNullException>(() => builder.UseSqliteStorage(_ => { }));
    }

    /// <summary>
    ///     Verifies the action overload rejects a null configuration callback.
    /// </summary>
    [Fact]
    public void UseSqliteStorage_Action_WhenConfigureNull_ShouldThrow()
    {
        var builder = new OutboxModuleBuilder();

        Assert.Throws<ArgumentNullException>(() => builder.UseSqliteStorage((Action<SqliteOutboxModuleBuilder>) null!));
    }

    /// <summary>
    ///     Verifies the action overload registers storage for deferred configuration and returns the same builder.
    /// </summary>
    [Fact]
    public void UseSqliteStorage_Action_ShouldReturnSameBuilder()
    {
        var builder = new OutboxModuleBuilder();
        var configured = false;

        var result = builder.UseSqliteStorage(sqlite =>
        {
            sqlite.UseConnectionString("Data Source=:memory:");
            configured = true;
        });

        Assert.Same(builder, result);
        Assert.True(builder.IsStorageConfigured);
        Assert.False(configured);
    }

    /// <summary>
    ///     Verifies the connection-string overload rejects a null builder.
    /// </summary>
    [Fact]
    public void UseSqliteStorage_ConnectionString_WhenBuilderNull_ShouldThrow()
    {
        OutboxModuleBuilder builder = null!;

        Assert.Throws<ArgumentNullException>(() => builder.UseSqliteStorage("Data Source=:memory:"));
    }

    /// <summary>
    ///     Verifies the connection-string overload rejects blank connection strings.
    /// </summary>
    /// <param name="connectionString">The invalid connection string.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void UseSqliteStorage_ConnectionString_WhenNullOrWhitespace_ShouldThrow(string? connectionString)
    {
        var builder = new OutboxModuleBuilder();

        Assert.ThrowsAny<ArgumentException>(() => builder.UseSqliteStorage(connectionString!));
    }

    /// <summary>
    ///     Verifies the connection-string overload registers storage for deferred configuration and returns the same builder.
    /// </summary>
    [Fact]
    public void UseSqliteStorage_ConnectionString_ShouldReturnSameBuilder()
    {
        var builder = new OutboxModuleBuilder();
        var configured = false;

        var result = builder.UseSqliteStorage(
            "Data Source=:memory:",
            sqlite =>
            {
                sqlite.DisableSchemaInitialization();
                configured = true;
            });

        Assert.Same(builder, result);
        Assert.True(builder.IsStorageConfigured);
        Assert.False(configured);
    }

    /// <summary>
    ///     Verifies the factory overload rejects a null builder.
    /// </summary>
    [Fact]
    public void UseSqliteStorage_Factory_WhenBuilderNull_ShouldThrow()
    {
        OutboxModuleBuilder builder = null!;
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");

        Assert.Throws<ArgumentNullException>(() => builder.UseSqliteStorage(factory));
    }

    /// <summary>
    ///     Verifies the factory overload rejects a null connection factory.
    /// </summary>
    [Fact]
    public void UseSqliteStorage_Factory_WhenFactoryNull_ShouldThrow()
    {
        var builder = new OutboxModuleBuilder();

        Assert.Throws<ArgumentNullException>(() => builder.UseSqliteStorage((SqliteConnectionFactory) null!));
    }

    /// <summary>
    ///     Verifies the factory overload registers storage for deferred configuration and returns the same builder.
    /// </summary>
    [Fact]
    public void UseSqliteStorage_Factory_ShouldReturnSameBuilder()
    {
        var builder = new OutboxModuleBuilder();
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var configured = false;

        var result = builder.UseSqliteStorage(
            factory,
            sqlite =>
            {
                sqlite.DisableSchemaInitialization();
                configured = true;
            });

        Assert.Same(builder, result);
        Assert.True(builder.IsStorageConfigured);
        Assert.False(configured);
    }

    /// <summary>
    ///     Verifies the module rejects a null builder action.
    /// </summary>
    [Fact]
    public void Module_Ctor_WhenBuilderNull_ShouldThrow()
    {
        Assert.Throws<ArgumentNullException>(() => new SqliteOutboxModule(null!));
    }

    /// <summary>
    ///     Verifies the module rejects a null module configuration.
    /// </summary>
    [Fact]
    public void Module_Build_WhenConfigurationNull_ShouldThrow()
    {
        var module = new SqliteOutboxModule(_ => { });

        Assert.Throws<ArgumentNullException>(() => module.Build(null!));
    }

    /// <summary>
    ///     Verifies building without a factory fails with a configuration exception.
    /// </summary>
    [Fact]
    public void Module_Build_WhenFactoryMissing_ShouldThrowConfigurationException()
    {
        var module = new SqliteOutboxModule(_ => { });
        var configuration = new FakeModuleConfiguration();

        var exception = Assert.Throws<OutboxSqliteStorageConfigurationException>(() =>
        {
            module.Build(configuration);
            foreach (var validate in configuration.CompositionValidations)
            {
                validate();
            }
        });

        Assert.Contains("connection factory", exception.Message);
    }

    /// <summary>
    ///     Verifies building without a factory succeeds once shared SQLite defaults are present, and running the
    ///     recorded composition validations registers the outbox stores from those defaults.
    /// </summary>
    [Fact]
    public void Module_Build_WhenSharedDefaultsRegisteredLater_ShouldRegisterStoresFromValidations()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var module = new SqliteOutboxModule(_ => { });
        var configuration = new FakeModuleConfiguration();

        module.Build(configuration);
        configuration.SetContext(new SqliteStorageDefaults { ConnectionFactory = factory });

        foreach (var validate in configuration.CompositionValidations)
        {
            validate();
        }

        var registered = configuration.Registry.Descriptors.Select(descriptor => descriptor.DependencyType).ToArray();
        Assert.Contains(typeof(IOutboxStore), registered);
        Assert.Contains(typeof(SqliteOutboxStoreRegistration), registered);
    }

    /// <summary>
    ///     Verifies building registers every outbox role, the startup task, and the diagnostic probe.
    /// </summary>
    [Fact]
    public void Module_Build_ShouldRegisterStoresStartupTaskAndDiagnosticCheck()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var module = new SqliteOutboxModule(sqlite => sqlite.UseConnectionFactory(factory));
        var configuration = new FakeModuleConfiguration();

        module.Build(configuration);

        var registered = configuration.Registry.Descriptors.Select(descriptor => descriptor.DependencyType).ToArray();
        Assert.Contains(typeof(IOutboxStore), registered);
        Assert.Contains(typeof(IOutboxLeaseStore), registered);
        Assert.Contains(typeof(IOutboxTargetedLeaseStore), registered);
        Assert.Contains(typeof(IOutboxStateWriter), registered);
        Assert.Contains(typeof(IOutboxDeadLetterStore), registered);
        Assert.Contains(typeof(IOutboxRetentionStore), registered);
        Assert.Contains(typeof(IOutboxDiagnosticsStore), registered);
        Assert.Contains(typeof(IOutboxMessageQuery), registered);
        Assert.Contains(typeof(IOutboxPurgeStore), registered);
        Assert.Contains(typeof(IOutboxProcessingStore), registered);
        Assert.Contains(typeof(IOutboxOperationsStore), registered);
        Assert.Contains(typeof(IOutboxWorkSignal), registered);
        Assert.Contains(typeof(SqliteOutboxWorkSignal), registered);
        Assert.Contains(typeof(SqliteOutboxStoreRegistration), registered);
        Assert.Contains(typeof(SqliteDatabaseOwner<SqliteOutboxModule>), registered);
        Assert.Contains(typeof(SqliteOutboxSchemaInitializer), configuration.StartupTasks);
        Assert.Contains(configuration.DiagnosticChecks, check => check.Name == "outbox.sqlite.schema");
        var storeRegistration = configuration.Registry.Descriptors.Single(descriptor => descriptor.DependencyType == typeof(IOutboxStore));
        Assert.Equal(InstanceLifetime.Singleton, storeRegistration.Lifetime);
    }

    /// <summary>
    ///     Verifies disabling schema initialization skips the startup task but keeps the probe.
    /// </summary>
    [Fact]
    public void Module_Build_WhenSchemaInitializationDisabled_ShouldSkipStartupTask()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var module = new SqliteOutboxModule(sqlite =>
        {
            sqlite.UseConnectionFactory(factory);
            sqlite.DisableSchemaInitialization();
        });
        var configuration = new FakeModuleConfiguration();

        module.Build(configuration);

        Assert.DoesNotContain(typeof(SqliteOutboxSchemaInitializer), configuration.StartupTasks);
        Assert.Contains(configuration.DiagnosticChecks, check => check.Name == "outbox.sqlite.schema");
    }

    /// <summary>
    ///     Verifies ambient registration adds the transactional participant and outbox services.
    /// </summary>
    [Fact]
    public void Module_Build_WhenAmbientEnabled_ShouldRegisterParticipant()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var module = new SqliteOutboxModule(sqlite =>
        {
            sqlite.UseConnectionFactory(factory);
            sqlite.EnableAmbientTransactionProvider();
        });
        var configuration = new FakeModuleConfiguration();

        module.Build(configuration);

        var registered = configuration.Registry.Descriptors.Select(descriptor => descriptor.DependencyType).ToArray();
        Assert.Contains(typeof(SqliteTransactionalOutboxParticipant), registered);
        Assert.Contains(typeof(ITransactionalOutbox), registered);
    }

    /// <summary>
    ///     Verifies the participant is skipped when ambient registration stays disabled.
    /// </summary>
    [Fact]
    public void Module_Build_WhenAmbientDisabled_ShouldSkipParticipant()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var module = new SqliteOutboxModule(sqlite => sqlite.UseConnectionFactory(factory));
        var configuration = new FakeModuleConfiguration();

        module.Build(configuration);

        var registered = configuration.Registry.Descriptors.Select(descriptor => descriptor.DependencyType).ToArray();
        Assert.DoesNotContain(typeof(SqliteTransactionalOutboxParticipant), registered);
        Assert.DoesNotContain(typeof(ITransactionalOutbox), registered);
    }

    /// <summary>
    ///     Verifies the registration rejects a null connection factory.
    /// </summary>
    [Fact]
    public void Registration_Ctor_WhenConnectionFactoryNull_ShouldThrow()
    {
        var options = new SqliteOutboxStoreOptions();

        Assert.Throws<ArgumentNullException>(() => new SqliteOutboxStoreRegistration(null!, options));
    }

    /// <summary>
    ///     Verifies the registration rejects null options.
    /// </summary>
    [Fact]
    public void Registration_Ctor_WhenOptionsNull_ShouldThrow()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");

        Assert.Throws<ArgumentNullException>(() => new SqliteOutboxStoreRegistration(factory, null!));
    }

    /// <summary>
    ///     Verifies the two-argument registration exposes the factory and options.
    /// </summary>
    [Fact]
    public void Registration_TwoArgCtor_ShouldExposeFactoryAndOptions()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var options = new SqliteOutboxStoreOptions { TableName = "registration_outbox" };

        var registration = new SqliteOutboxStoreRegistration(factory, options);

        Assert.Same(factory, registration.ConnectionFactory);
        Assert.Same(options, registration.Options);
    }

    /// <summary>
    ///     Verifies the registration creates a transactional store bound to a caller transaction.
    /// </summary>
    [Fact]
    public async Task Registration_CreateTransactionalStore_ShouldReturnBoundStore()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        var registration = new SqliteOutboxStoreRegistration(factory, new SqliteOutboxStoreOptions());
        var lease = await factory.OpenConnectionAsync().ConfigureAwait(false);
        try
        {
            using var transaction = lease.Connection.BeginTransaction();

            var bound = registration.CreateTransactionalStore(lease.Connection, transaction);

            Assert.NotNull(bound);
            Assert.IsAssignableFrom<ITransactionalOutboxStore>(bound);
        }
        finally
        {
            await lease.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies the store rejects a null connection factory.
    /// </summary>
    [Fact]
    public void Store_Ctor_WhenConnectionFactoryNull_ShouldThrow()
    {
        Assert.Throws<ArgumentNullException>(() => new SqliteOutboxStore(null!));
    }

    /// <summary>
    ///     Verifies appending a null envelope is rejected.
    /// </summary>
    [Fact]
    public async Task AddAsync_WhenEnvelopeNull_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        await Assert.ThrowsAsync<ArgumentNullException>(() => store.AddAsync(null!)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies appending a null batch is rejected.
    /// </summary>
    [Fact]
    public async Task AddBatchAsync_WhenEnvelopesNull_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        await Assert.ThrowsAsync<ArgumentNullException>(() => store.AddBatchAsync(null!)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies an empty batch returns no append results.
    /// </summary>
    [Fact]
    public async Task AddBatchAsync_WhenEmpty_ShouldReturnEmpty()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        var results = await store.AddBatchAsync([]).ConfigureAwait(false);

        Assert.Empty(results);
    }

    /// <summary>
    ///     Verifies a single envelope is persisted as an enqueued row.
    /// </summary>
    [Fact]
    public async Task AddAsync_ShouldPersistPendingEnvelope()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var envelope = CreateEnvelope(Guid.NewGuid(), DateTimeOffset.UtcNow);

        var result = await store.AddAsync(envelope).ConfigureAwait(false);

        Assert.Equal(OutboxEnqueueOutcome.Enqueued, result.Outcome);
        Assert.Equal(envelope.Id, result.Envelope.Id);
        var counts = await store.GetStatusCountsAsync().ConfigureAwait(false);
        counts[OutboxStatus.Pending].Should().Be(1);
    }

    /// <summary>
    ///     Verifies a one-item batch delegates to the single insert path.
    /// </summary>
    [Fact]
    public async Task AddBatchAsync_WithSingleEnvelope_ShouldEnqueueOneRow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        var results = await store.AddBatchAsync([CreateEnvelope(Guid.NewGuid(), DateTimeOffset.UtcNow)]).ConfigureAwait(false);

        Assert.Single(results);
        Assert.Equal(OutboxEnqueueOutcome.Enqueued, results[0].Outcome);
    }

    /// <summary>
    ///     Verifies re-adding the same message returns the stored row without a duplicate.
    /// </summary>
    [Fact]
    public async Task AddAsync_WhenSameIdReadded_ShouldReturnAlreadyEnqueued()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var messageId = Guid.NewGuid();
        var envelope = CreateEnvelope(messageId, DateTimeOffset.UtcNow);
        await store.AddAsync(envelope).ConfigureAwait(false);

        var result = await store.AddAsync(CreateEnvelope(messageId, DateTimeOffset.UtcNow)).ConfigureAwait(false);

        Assert.Equal(OutboxEnqueueOutcome.AlreadyEnqueued, result.Outcome);
        Assert.Equal(messageId, result.Envelope.Id);
        var counts = await store.GetStatusCountsAsync().ConfigureAwait(false);
        counts[OutboxStatus.Pending].Should().Be(1);
    }

    /// <summary>
    ///     Verifies strict conflicts fail when the same identifier carries different content.
    /// </summary>
    [Fact]
    public async Task AddAsync_WhenStrictConflictOnSameId_ShouldThrowIdempotencyConflict()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var messageId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(messageId, DateTimeOffset.UtcNow)).ConfigureAwait(false);
        var conflicting = CreateEnvelope(messageId, DateTimeOffset.UtcNow) with
        {
            Payload = """{"orderId":"different"}""",
            IdempotencyConflictMode = IdempotencyConflictMode.Strict
        };

        await Assert.ThrowsAsync<IdempotencyConflictException>(() => store.AddAsync(conflicting)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies the same message identifier under another tenant is a conflict.
    /// </summary>
    [Fact]
    public async Task AddAsync_WhenSameIdDifferentTenant_ShouldThrowIdempotencyConflict()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var messageId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(messageId, DateTimeOffset.UtcNow, tenantId: "tenant-a")).ConfigureAwait(false);

        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => store.AddAsync(CreateEnvelope(messageId, DateTimeOffset.UtcNow, tenantId: "tenant-b"))).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies a batch inserts new rows and resolves a repeated identifier in order.
    /// </summary>
    [Fact]
    public async Task AddBatchAsync_WithDuplicateId_ShouldInsertNewAndResolveExisting()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        var repeatedId = Guid.NewGuid();
        var envelopes = new[]
        {
            CreateEnvelope(repeatedId, now),
            CreateEnvelope(Guid.NewGuid(), now.AddMilliseconds(1)),
            CreateEnvelope(repeatedId, now.AddMilliseconds(2))
        };

        var results = await store.AddBatchAsync(envelopes).ConfigureAwait(false);

        results.Should().HaveCount(3);
        results[0].Outcome.Should().Be(OutboxEnqueueOutcome.Enqueued);
        results[1].Outcome.Should().Be(OutboxEnqueueOutcome.Enqueued);
        results[2].Outcome.Should().Be(OutboxEnqueueOutcome.AlreadyEnqueued);
        var counts = await store.GetStatusCountsAsync().ConfigureAwait(false);
        counts[OutboxStatus.Pending].Should().Be(2);
    }

    /// <summary>
    ///     Verifies binding to a null connection or transaction is rejected.
    /// </summary>
    [Fact]
    public async Task UseExistingConnection_WhenNullArguments_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        var store = new SqliteOutboxStore(factory);
        var lease = await factory.OpenConnectionAsync().ConfigureAwait(false);
        try
        {
            using var transaction = lease.Connection.BeginTransaction();

            Assert.Throws<ArgumentNullException>(() => store.UseExistingConnection(null!, transaction));
            Assert.Throws<ArgumentNullException>(() => store.UseExistingConnection(lease.Connection, null!));
        }
        finally
        {
            await lease.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies a transaction from another connection cannot bound to the supplied connection.
    /// </summary>
    [Fact]
    public async Task UseExistingConnection_WhenTransactionBelongsToAnotherConnection_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        var store = new SqliteOutboxStore(factory);
        var first = await factory.OpenConnectionAsync().ConfigureAwait(false);
        var second = await factory.OpenConnectionAsync().ConfigureAwait(false);
        try
        {
            using var foreignTransaction = second.Connection.BeginTransaction();

            Assert.Throws<ArgumentException>(() => store.UseExistingConnection(first.Connection, foreignTransaction));
        }
        finally
        {
            await first.DisposeAsync().ConfigureAwait(false);
            await second.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies binding to a closed connection is rejected.
    /// </summary>
    [Fact]
    public void UseExistingConnection_WhenConnectionClosed_ShouldThrow()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var store = new SqliteOutboxStore(factory);
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var transaction = connection.BeginTransaction();
        connection.Close();

        Assert.Throws<ArgumentException>(() => store.UseExistingConnection(connection, transaction));

        transaction.Dispose();
        connection.Dispose();
    }

    /// <summary>
    ///     Verifies leasing a null request is rejected.
    /// </summary>
    [Fact]
    public async Task LeasePendingAsync_WhenRequestNull_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        await Assert.ThrowsAsync<ArgumentNullException>(() => store.LeasePendingAsync(null!)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies non-positive lease batch sizes are rejected.
    /// </summary>
    /// <param name="batchSize">The invalid batch size.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task LeasePendingAsync_WhenBatchSizeInvalid_ShouldThrow(int batchSize)
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var request = new OutboxLeaseRequest
        {
            BatchSize = batchSize,
            LeaseOwner = "owner",
            Now = DateTimeOffset.UtcNow,
            LeaseDuration = TimeSpan.FromMinutes(5)
        };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.LeasePendingAsync(request)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies blank lease owners are rejected.
    /// </summary>
    /// <param name="leaseOwner">The invalid lease owner.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task LeasePendingAsync_WhenLeaseOwnerInvalid_ShouldThrow(string? leaseOwner)
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var request = new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = leaseOwner!,
            Now = DateTimeOffset.UtcNow,
            LeaseDuration = TimeSpan.FromMinutes(5)
        };

        await Assert.ThrowsAnyAsync<ArgumentException>(() => store.LeasePendingAsync(request)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies non-positive lease durations are rejected.
    /// </summary>
    [Fact]
    public async Task LeasePendingAsync_WhenLeaseDurationInvalid_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var request = new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "owner",
            Now = DateTimeOffset.UtcNow,
            LeaseDuration = TimeSpan.Zero
        };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.LeasePendingAsync(request)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies a non-positive per-tenant cap is rejected.
    /// </summary>
    [Fact]
    public async Task LeasePendingAsync_WhenMaxPerTenantInvalid_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var request = new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "owner",
            Now = DateTimeOffset.UtcNow,
            LeaseDuration = TimeSpan.FromMinutes(5),
            MaxPerTenant = 0
        };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.LeasePendingAsync(request)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies leasing from an empty table returns no envelopes.
    /// </summary>
    [Fact]
    public async Task LeasePendingAsync_WhenEmpty_ShouldReturnEmpty()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "owner",
            Now = DateTimeOffset.UtcNow,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        Assert.Empty(leased);
    }

    /// <summary>
    ///     Verifies leasing claims due rows, stamps the owner, and skips future-visible rows.
    /// </summary>
    [Fact]
    public async Task LeasePendingAsync_ShouldLeaseDueAndSkipFutureVisible()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), now)).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), now.AddMilliseconds(1), visibleAfter: now.AddHours(1))).ConfigureAwait(false);

        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        Assert.Single(leased);
        Assert.Equal("publisher-1", leased[0].LeaseOwner);
        Assert.Equal(OutboxStatus.Publishing, leased[0].Status);
        Assert.Equal(1, leased[0].AttemptCount);
        Assert.Equal(1, leased[0].LeaseGeneration);
        Assert.NotNull(leased[0].LeaseExpiresAt);
    }

    /// <summary>
    ///     Verifies an active lease is not reissued to another publisher.
    /// </summary>
    [Fact]
    public async Task LeasePendingAsync_WhenLeased_ShouldNotReissueToAnotherOwner()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), now)).ConfigureAwait(false);
        var first = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);
        Assert.Single(first);

        var second = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-2",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        Assert.Empty(second);
    }

    /// <summary>
    ///     Verifies a per-tenant cap spreads one lease call across tenants.
    /// </summary>
    [Fact]
    public async Task LeasePendingAsync_WithMaxPerTenant_ShouldCapEveryTenant()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        var envelopes = new[]
        {
            CreateEnvelope(Guid.NewGuid(), now, tenantId: "tenant-busy"),
            CreateEnvelope(Guid.NewGuid(), now.AddMilliseconds(1), tenantId: "tenant-busy"),
            CreateEnvelope(Guid.NewGuid(), now.AddMilliseconds(2), tenantId: "tenant-busy"),
            CreateEnvelope(Guid.NewGuid(), now.AddMilliseconds(3), tenantId: "tenant-quiet")
        };
        await store.AddBatchAsync(envelopes).ConfigureAwait(false);

        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "capped-publisher",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5),
            MaxPerTenant = 2
        }).ConfigureAwait(false);

        leased.Should().HaveCount(3);
        leased.Count(envelope => envelope.TenantId == "tenant-busy").Should().Be(2);
        leased.Count(envelope => envelope.TenantId == "tenant-quiet").Should().Be(1);
    }

    /// <summary>
    ///     Verifies tenant filters isolate leased rows and blank filters match unscoped rows.
    /// </summary>
    [Fact]
    public async Task LeasePendingAsync_WithTenantFilter_ShouldIsolateTenants()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), now)).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), now.AddMilliseconds(1), tenantId: "tenant-a")).ConfigureAwait(false);

        var scoped = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "tenant-a-publisher",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5),
            TenantId = "tenant-a"
        }).ConfigureAwait(false);

        Assert.Single(scoped);
        Assert.Equal("tenant-a", scoped[0].TenantId);

        var unscoped = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "unscoped-publisher",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5),
            TenantId = string.Empty
        }).ConfigureAwait(false);

        Assert.Single(unscoped);
        Assert.True(string.IsNullOrEmpty(unscoped[0].TenantId));
    }

    /// <summary>
    ///     Verifies targeted leasing rejects missing requests, identifiers, owners, and durations.
    /// </summary>
    [Fact]
    public async Task LeaseByIdAsync_WhenArgumentsInvalid_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;

        await Assert.ThrowsAsync<ArgumentNullException>(() => store.LeaseByIdAsync(null!)).ConfigureAwait(false);
        await Assert.ThrowsAsync<ArgumentNullException>(() => store.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = null!,
            LeaseOwner = "owner",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        })).ConfigureAwait(false);
        await Assert.ThrowsAsync<ArgumentException>(() => store.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [Guid.NewGuid()],
            LeaseOwner = "  ",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        })).ConfigureAwait(false);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [Guid.NewGuid()],
            LeaseOwner = "owner",
            Now = now,
            LeaseDuration = TimeSpan.Zero
        })).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies targeted leasing with no identifiers returns no envelopes.
    /// </summary>
    [Fact]
    public async Task LeaseByIdAsync_WhenEmpty_ShouldReturnEmpty()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        var leased = await store.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [],
            LeaseOwner = "owner",
            Now = DateTimeOffset.UtcNow,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        Assert.Empty(leased);
    }

    /// <summary>
    ///     Verifies targeted leasing claims only the requested due identifiers.
    /// </summary>
    [Fact]
    public async Task LeaseByIdAsync_ShouldLeaseOnlyRequestedIds()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(firstId, now)).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(secondId, now.AddMilliseconds(1))).ConfigureAwait(false);

        var leased = await store.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [firstId, Guid.NewGuid()],
            LeaseOwner = "targeted-publisher",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        Assert.Single(leased);
        Assert.Equal(firstId, leased[0].Id);
        Assert.Equal("targeted-publisher", leased[0].LeaseOwner);
    }

    /// <summary>
    ///     Verifies targeted leasing honors the tenant filter.
    /// </summary>
    [Fact]
    public async Task LeaseByIdAsync_WithTenantFilter_ShouldIsolateTenants()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        var messageId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(messageId, now, tenantId: "tenant-a")).ConfigureAwait(false);

        var mismatched = await store.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [messageId],
            LeaseOwner = "owner",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5),
            TenantId = "tenant-b"
        }).ConfigureAwait(false);

        Assert.Empty(mismatched);

        var matched = await store.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [messageId],
            LeaseOwner = "owner",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5),
            TenantId = "tenant-a"
        }).ConfigureAwait(false);

        Assert.Single(matched);
    }

    /// <summary>
    ///     Verifies lease renewal rejects missing requests, owners, and durations.
    /// </summary>
    [Fact]
    public async Task RenewLeaseAsync_WhenArgumentsInvalid_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var messageId = Guid.NewGuid();

        await Assert.ThrowsAsync<ArgumentNullException>(() => store.RenewLeaseAsync(null!)).ConfigureAwait(false);
        await Assert.ThrowsAsync<ArgumentException>(() => store.RenewLeaseAsync(
            new LeaseRenewalRequest(messageId, "  ", 1, TimeSpan.FromMinutes(5), DateTimeOffset.UtcNow))).ConfigureAwait(false);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.RenewLeaseAsync(
            new LeaseRenewalRequest(messageId, "owner", 1, TimeSpan.Zero, DateTimeOffset.UtcNow))).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies renewal extends the matching lease and rejects stale or foreign owners.
    /// </summary>
    [Fact]
    public async Task RenewLeaseAsync_ShouldExtendMatchingLeaseOnly()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        var messageId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(messageId, now)).ConfigureAwait(false);
        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);
        Assert.Single(leased);

        var renewed = await store.RenewLeaseAsync(new LeaseRenewalRequest(
            messageId, "publisher-1", leased[0].LeaseGeneration, TimeSpan.FromMinutes(10), now.AddMinutes(10))).ConfigureAwait(false);

        Assert.True(renewed);
        var wrongOwner = await store.RenewLeaseAsync(new LeaseRenewalRequest(
            messageId, "publisher-2", leased[0].LeaseGeneration, TimeSpan.FromMinutes(10), now.AddMinutes(10))).ConfigureAwait(false);
        Assert.False(wrongOwner);
        var wrongGeneration = await store.RenewLeaseAsync(new LeaseRenewalRequest(
            messageId, "publisher-1", leased[0].LeaseGeneration + 99, TimeSpan.FromMinutes(10), now.AddMinutes(10))).ConfigureAwait(false);
        Assert.False(wrongGeneration);
    }

    /// <summary>
    ///     Verifies lease release rejects missing requests and owners.
    /// </summary>
    [Fact]
    public async Task ReleaseLeaseAsync_WhenArgumentsInvalid_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var messageId = Guid.NewGuid();

        await Assert.ThrowsAsync<ArgumentNullException>(() => store.ReleaseLeaseAsync(null!)).ConfigureAwait(false);
        await Assert.ThrowsAsync<ArgumentException>(() => store.ReleaseLeaseAsync(
            new LeaseReleaseRequest(messageId, string.Empty, 1))).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies release returns the row to pending with a decremented attempt count.
    /// </summary>
    [Fact]
    public async Task ReleaseLeaseAsync_ShouldReturnRowToPending()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        var messageId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(messageId, now)).ConfigureAwait(false);
        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);
        Assert.Single(leased);

        var released = await store.ReleaseLeaseAsync(new LeaseReleaseRequest(
            messageId, "publisher-1", leased[0].LeaseGeneration)).ConfigureAwait(false);

        Assert.True(released);
        var page = await store.QueryAsync(new OutboxMessageFilter(), new OutboxMessagePageRequest()).ConfigureAwait(false);
        Assert.Single(page.Items);
        Assert.Equal(OutboxStatus.Pending, page.Items[0].Status);
        Assert.Equal(0, page.Items[0].AttemptCount);

        var repeated = await store.ReleaseLeaseAsync(new LeaseReleaseRequest(
            messageId, "publisher-1", leased[0].LeaseGeneration)).ConfigureAwait(false);
        Assert.False(repeated);
    }

    /// <summary>
    ///     Verifies targeted release rejects missing requests and owners.
    /// </summary>
    [Fact]
    public async Task ReleaseByIdAsync_WhenArgumentsInvalid_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var messageId = Guid.NewGuid();

        await Assert.ThrowsAsync<ArgumentNullException>(() => store.ReleaseByIdAsync(null!)).ConfigureAwait(false);
        await Assert.ThrowsAsync<ArgumentException>(() => store.ReleaseByIdAsync(
            new OutboxTargetedReleaseRequest(messageId, " ", 1, DateTimeOffset.UtcNow))).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies targeted release hides the row until the supplied visible time.
    /// </summary>
    [Fact]
    public async Task ReleaseByIdAsync_WithFutureVisibleAfter_ShouldDelayReleasing()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        var messageId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(messageId, now)).ConfigureAwait(false);
        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);
        Assert.Single(leased);

        var released = await store.ReleaseByIdAsync(new OutboxTargetedReleaseRequest(
            messageId, "publisher-1", leased[0].LeaseGeneration, now.AddHours(1))).ConfigureAwait(false);

        Assert.True(released);
        var hidden = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-2",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);
        Assert.Empty(hidden);
    }

    /// <summary>
    ///     Verifies persisting a null batch is rejected.
    /// </summary>
    [Fact]
    public async Task PersistAsync_WhenEnvelopesNull_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        await Assert.ThrowsAsync<ArgumentNullException>(() => store.PersistAsync(null!)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies persisting an empty batch returns the empty result.
    /// </summary>
    [Fact]
    public async Task PersistAsync_WhenEmpty_ShouldReturnEmpty()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        var result = await store.PersistAsync([]).ConfigureAwait(false);

        Assert.Equal(0, result.AppliedCount);
        Assert.Equal(0, result.SkippedCount);
    }

    /// <summary>
    ///     Verifies envelopes in a non-terminal status are rejected.
    /// </summary>
    [Fact]
    public async Task PersistAsync_WhenStatusNotTerminal_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var envelope = CreateEnvelope(Guid.NewGuid(), DateTimeOffset.UtcNow);

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.PersistAsync([envelope])).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies published envelopes transition to the published status.
    /// </summary>
    [Fact]
    public async Task PersistAsync_WithPublished_ShouldMarkRowPublished()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        var messageId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(messageId, now)).ConfigureAwait(false);
        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);
        Assert.Single(leased);

        var result = await store.PersistAsync([leased[0].AsPublished(now)]).ConfigureAwait(false);

        Assert.Equal(1, result.AppliedCount);
        Assert.Equal(0, result.SkippedCount);
        var counts = await store.GetStatusCountsAsync().ConfigureAwait(false);
        counts[OutboxStatus.Published].Should().Be(1);
    }

    /// <summary>
    ///     Verifies failed envelopes record the error and stay retryable.
    /// </summary>
    [Fact]
    public async Task PersistAsync_WithFailed_ShouldRecordError()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), now)).ConfigureAwait(false);
        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);
        Assert.Single(leased);

        var result = await store.PersistAsync(
            [leased[0].AsFailed(MessageFailure.FromError("boom", now))]).ConfigureAwait(false);

        Assert.Equal(1, result.AppliedCount);
        var counts = await store.GetStatusCountsAsync().ConfigureAwait(false);
        counts[OutboxStatus.Failed].Should().Be(1);
        var summaries = await store.GetFailureSummaryAsync().ConfigureAwait(false);
        Assert.Single(summaries);
        Assert.Equal("boom", summaries[0].LastError);
    }

    /// <summary>
    ///     Verifies dead-lettered envelopes move to the dead-letter status.
    /// </summary>
    [Fact]
    public async Task PersistAsync_WithDeadLettered_ShouldMarkRowDeadLettered()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        var messageId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(messageId, now)).ConfigureAwait(false);
        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);
        Assert.Single(leased);

        var result = await store.PersistAsync(
            [leased[0].AsDeadLettered(MessageFailure.FromError("gave up", now))]).ConfigureAwait(false);

        Assert.Equal(1, result.AppliedCount);
        var counts = await store.GetStatusCountsAsync().ConfigureAwait(false);
        counts[OutboxStatus.DeadLettered].Should().Be(1);
    }

    /// <summary>
    ///     Verifies terminal updates that lost the lease are reported as skipped.
    /// </summary>
    [Fact]
    public async Task PersistAsync_WhenLeaseGuardMismatches_ShouldSkipRow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        var messageId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(messageId, now)).ConfigureAwait(false);
        var stale = CreateEnvelope(messageId, now) with
        {
            Status = OutboxStatus.Published,
            LeaseOwner = "someone-else",
            LeaseGeneration = 99,
            AttemptCount = 1,
            PublishedAt = now
        };

        var result = await store.PersistAsync([stale]).ConfigureAwait(false);

        Assert.Equal(0, result.AppliedCount);
        Assert.Equal(1, result.SkippedCount);
    }

    /// <summary>
    ///     Verifies requeueing a null batch is rejected.
    /// </summary>
    [Fact]
    public async Task RequeueAsync_WhenMessageIdsNull_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        await Assert.ThrowsAsync<ArgumentNullException>(() => store.RequeueAsync(null!)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies requeueing an empty batch reports zero requested and requeued rows.
    /// </summary>
    [Fact]
    public async Task RequeueAsync_WhenEmpty_ShouldReturnZeroCounts()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        var result = await store.RequeueAsync([]).ConfigureAwait(false);

        Assert.Equal(new RequeueResult(0, 0), result);
    }

    /// <summary>
    ///     Verifies a single dead-lettered row returns to pending through the single-row path.
    /// </summary>
    [Fact]
    public async Task RequeueAsync_WithSingleDeadLettered_ShouldReturnRowToPending()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        var messageId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(messageId, now)).ConfigureAwait(false);
        await DeadLetterAsync(store, messageId, now).ConfigureAwait(false);

        var result = await store.RequeueAsync([messageId]).ConfigureAwait(false);

        Assert.Equal(new RequeueResult(1, 1), result);
        var counts = await store.GetStatusCountsAsync().ConfigureAwait(false);
        counts[OutboxStatus.Pending].Should().Be(1);
    }

    /// <summary>
    ///     Verifies a batch requeue replays dead-lettered rows and ignores other statuses.
    /// </summary>
    [Fact]
    public async Task RequeueAsync_WithBatch_ShouldRequeueOnlyDeadLettered()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var pendingId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(firstId, now)).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(secondId, now.AddMilliseconds(1))).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(pendingId, now.AddMilliseconds(2))).ConfigureAwait(false);
        await DeadLetterAsync(store, firstId, now).ConfigureAwait(false);
        await DeadLetterAsync(store, secondId, now).ConfigureAwait(false);

        var result = await store.RequeueAsync([firstId, secondId, pendingId]).ConfigureAwait(false);

        Assert.Equal(new RequeueResult(3, 2), result);
        var counts = await store.GetStatusCountsAsync().ConfigureAwait(false);
        counts[OutboxStatus.Pending].Should().Be(3);
    }

    /// <summary>
    ///     Verifies retention deletes only old published rows.
    /// </summary>
    [Fact]
    public async Task DeletePublishedOlderThanAsync_ShouldDeleteOnlyOldPublished()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        var oldId = Guid.NewGuid();
        var recentId = Guid.NewGuid();
        var pendingId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(oldId, now.AddDays(-30))).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(recentId, now)).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(pendingId, now)).ConfigureAwait(false);
        await PublishAsync(store, oldId, now.AddDays(-30)).ConfigureAwait(false);
        await PublishAsync(store, recentId, now).ConfigureAwait(false);

        var deleted = await store.DeletePublishedOlderThanAsync(now.AddDays(-1)).ConfigureAwait(false);

        Assert.Equal(1, deleted);
        var page = await store.QueryAsync(
            new OutboxMessageFilter { MessageId = oldId }, new OutboxMessagePageRequest()).ConfigureAwait(false);
        Assert.Empty(page.Items);
    }

    /// <summary>
    ///     Verifies status counts are empty before any write.
    /// </summary>
    [Fact]
    public async Task GetStatusCountsAsync_WhenEmpty_ShouldReturnEmpty()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        var counts = await store.GetStatusCountsAsync().ConfigureAwait(false);

        Assert.Empty(counts);
    }

    /// <summary>
    ///     Verifies the failure summary is empty before any failure.
    /// </summary>
    [Fact]
    public async Task GetFailureSummaryAsync_WhenEmpty_ShouldReturnEmpty()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        var summaries = await store.GetFailureSummaryAsync().ConfigureAwait(false);

        Assert.Empty(summaries);
    }

    /// <summary>
    ///     Verifies the failure summary groups failed and dead-lettered rows by contract.
    /// </summary>
    [Fact]
    public async Task GetFailureSummaryAsync_WithFailures_ShouldGroupByContract()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), now, contractName: "tests.summary.failed")).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), now.AddMilliseconds(1), contractName: "tests.summary.failed")).ConfigureAwait(false);
        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);
        Assert.Equal(2, leased.Count);
        await store.PersistAsync([leased[0].AsFailed(MessageFailure.FromError("first", now))]).ConfigureAwait(false);
        await store.PersistAsync([leased[1].AsDeadLettered(MessageFailure.FromError("second", now))]).ConfigureAwait(false);

        var summaries = await store.GetFailureSummaryAsync().ConfigureAwait(false);

        Assert.Single(summaries);
        Assert.Equal("tests.summary.failed", summaries[0].ContractName);
        Assert.Equal(1, summaries[0].ContractVersion);
        Assert.Equal(1, summaries[0].FailedCount);
        Assert.Equal(1, summaries[0].DeadLetteredCount);
        Assert.NotNull(summaries[0].LastFailedAt);
    }

    /// <summary>
    ///     Verifies schema info reports the outbox component and current version.
    /// </summary>
    [Fact]
    public async Task GetSchemaInfoAsync_ShouldReportOutboxComponent()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        var info = await store.GetSchemaInfoAsync().ConfigureAwait(false);

        Assert.Equal(SqliteSchemaComponents.Outbox, info.Component);
        Assert.Equal(SqliteOutboxSchema.CurrentSchemaVersion, info.ExpectedVersion);
        Assert.Equal(SqliteOutboxSchema.CurrentSchemaVersion, info.RecordedVersion);
        Assert.Equal("litebus_outbox_messages", info.TableName);
    }

    /// <summary>
    ///     Verifies schema info honors a custom table name.
    /// </summary>
    [Fact]
    public async Task GetSchemaInfoAsync_WithCustomTable_ShouldReportCustomTable()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var options = new SqliteOutboxStoreOptions { TableName = "custom_outbox_info" };
        await SqliteOutboxSchema.EnsureAsync(_fixture.CreateConnectionFactory(), options).ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory(), options);

        var info = await store.GetSchemaInfoAsync().ConfigureAwait(false);

        Assert.Equal("custom_outbox_info", info.TableName);
    }

    /// <summary>
    ///     Verifies schema info honors a canceled token before touching the database.
    /// </summary>
    [Fact]
    public async Task GetSchemaInfoAsync_WhenCanceled_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => store.GetSchemaInfoAsync(new CancellationToken(canceled: true))).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies querying rejects missing filters, pages, and invalid cursors.
    /// </summary>
    [Fact]
    public async Task QueryAsync_WhenArgumentsInvalid_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => store.QueryAsync(null!, new OutboxMessagePageRequest())).ConfigureAwait(false);
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => store.QueryAsync(new OutboxMessageFilter(), null!)).ConfigureAwait(false);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => store.QueryAsync(new OutboxMessageFilter(), new OutboxMessagePageRequest { PageSize = 0 })).ConfigureAwait(false);
        await Assert.ThrowsAsync<ArgumentException>(
            () => store.QueryAsync(new OutboxMessageFilter(), new OutboxMessagePageRequest { Cursor = "not-a-cursor" })).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies querying an empty table returns an empty page without a cursor.
    /// </summary>
    [Fact]
    public async Task QueryAsync_WhenEmpty_ShouldReturnEmptyPage()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        var page = await store.QueryAsync(new OutboxMessageFilter(), new OutboxMessagePageRequest()).ConfigureAwait(false);

        Assert.Empty(page.Items);
        Assert.False(page.HasMore);
        Assert.Null(page.NextCursor);
    }

    /// <summary>
    ///     Verifies query filters match contract, topic, tenant, status, and message identifiers.
    /// </summary>
    [Fact]
    public async Task QueryAsync_WithFilters_ShouldMatchSelectedRows()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(firstId, now, contractName: "tests.query.one", topic: "orders", tenantId: "tenant-a")).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(secondId, now.AddMilliseconds(1), contractName: "tests.query.two", topic: "billing", tenantId: "tenant-b")).ConfigureAwait(false);

        var byContract = await store.QueryAsync(
            new OutboxMessageFilter { ContractName = "tests.query.one" }, new OutboxMessagePageRequest()).ConfigureAwait(false);
        Assert.Single(byContract.Items);
        Assert.Equal(firstId, byContract.Items[0].Id);

        var byTopic = await store.QueryAsync(
            new OutboxMessageFilter { Topic = "billing" }, new OutboxMessagePageRequest()).ConfigureAwait(false);
        Assert.Single(byTopic.Items);
        Assert.Equal(secondId, byTopic.Items[0].Id);

        var byTenant = await store.QueryAsync(
            new OutboxMessageFilter { TenantId = "tenant-b" }, new OutboxMessagePageRequest()).ConfigureAwait(false);
        Assert.Single(byTenant.Items);
        Assert.Equal(secondId, byTenant.Items[0].Id);

        var byStatus = await store.QueryAsync(
            new OutboxMessageFilter { Statuses = [OutboxStatus.Pending] }, new OutboxMessagePageRequest()).ConfigureAwait(false);
        Assert.Equal(2, byStatus.Items.Count);

        var byIds = await store.QueryAsync(
            new OutboxMessageFilter { MessageIds = [secondId] }, new OutboxMessagePageRequest()).ConfigureAwait(false);
        Assert.Single(byIds.Items);
        Assert.Equal(secondId, byIds.Items[0].Id);

        var byCreatedRange = await store.QueryAsync(
            new OutboxMessageFilter { CreatedAfter = now.AddHours(-1), CreatedBefore = now.AddHours(1) },
            new OutboxMessagePageRequest()).ConfigureAwait(false);
        Assert.Equal(2, byCreatedRange.Items.Count);
    }

    /// <summary>
    ///     Verifies keyset pagination walks the table in creation order.
    /// </summary>
    [Fact]
    public async Task QueryAsync_WithPaging_ShouldWalkPagesInOrder()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), now)).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), now.AddMilliseconds(1))).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), now.AddMilliseconds(2))).ConfigureAwait(false);

        var first = await store.QueryAsync(new OutboxMessageFilter(), new OutboxMessagePageRequest { PageSize = 2 }).ConfigureAwait(false);

        Assert.Equal(2, first.Items.Count);
        Assert.True(first.HasMore);
        Assert.NotNull(first.NextCursor);

        var second = await store.QueryAsync(
            new OutboxMessageFilter(), new OutboxMessagePageRequest { PageSize = 2, Cursor = first.NextCursor }).ConfigureAwait(false);

        Assert.Single(second.Items);
        Assert.False(second.HasMore);
        Assert.Null(second.NextCursor);
        Assert.True(second.Items[0].CreatedAt >= first.Items[1].CreatedAt);
    }

    /// <summary>
    ///     Verifies purging a null filter is rejected.
    /// </summary>
    [Fact]
    public async Task PurgeAsync_WhenFilterNull_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());

        await Assert.ThrowsAsync<ArgumentNullException>(() => store.PurgeAsync(null!)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies purging removes only rows that match the filter.
    /// </summary>
    [Fact]
    public async Task PurgeAsync_WithDeadLetteredFilter_ShouldRemoveOnlyMatching()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        var now = DateTimeOffset.UtcNow;
        var deadId = Guid.NewGuid();
        var pendingId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(deadId, now)).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(pendingId, now.AddMilliseconds(1))).ConfigureAwait(false);
        await DeadLetterAsync(store, deadId, now).ConfigureAwait(false);

        var purged = await store.PurgeAsync(OutboxMessageFilter.DeadLettered).ConfigureAwait(false);

        Assert.Equal(1, purged);
        var remaining = await store.QueryAsync(new OutboxMessageFilter(), new OutboxMessagePageRequest()).ConfigureAwait(false);
        Assert.Single(remaining.Items);
        Assert.Equal(pendingId, remaining.Items[0].Id);
    }

    /// <summary>
    ///     Verifies the current outbox schema version is one.
    /// </summary>
    [Fact]
    public void Schema_CurrentSchemaVersion_ShouldBeOne()
    {
        Assert.Equal(1, SqliteOutboxSchema.CurrentSchemaVersion);
    }

    /// <summary>
    ///     Verifies the package ships the create and ensure-indexes scripts.
    /// </summary>
    [Fact]
    public void Schema_SqlFiles_ShouldContainCreateAndEnsureIndexes()
    {
        Assert.Equal(2, SqliteOutboxSchema.SqlFiles.Count);
    }

    /// <summary>
    ///     Verifies the default create script targets the default table.
    /// </summary>
    [Fact]
    public void Schema_GetCreateScript_WhenNull_ShouldRenderDefaultTable()
    {
        var script = SqliteOutboxSchema.GetCreateScript();

        Assert.Contains("litebus_outbox_messages", script);
        Assert.Contains("CREATE TABLE", script, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Verifies the create script renders a custom table name.
    /// </summary>
    [Fact]
    public void Schema_GetCreateScript_WithCustomOptions_ShouldRenderCustomTable()
    {
        var script = SqliteOutboxSchema.GetCreateScript(new SqliteOutboxStoreOptions { TableName = "custom_script_outbox" });

        Assert.Contains("custom_script_outbox", script);
    }

    /// <summary>
    ///     Verifies schema bootstrap rejects a null connection factory.
    /// </summary>
    [Fact]
    public async Task Schema_EnsureAndValidate_WhenFactoryNull_ShouldThrow()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => SqliteOutboxSchema.EnsureAsync(null!)).ConfigureAwait(false);
        await Assert.ThrowsAsync<ArgumentNullException>(() => SqliteOutboxSchema.ValidateAsync(null!)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies validation fails on a database without the outbox schema.
    /// </summary>
    [Fact]
    public async Task Schema_ValidateAsync_WhenMissing_ShouldThrowDrift()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await Assert.ThrowsAsync<SqliteSchemaDriftException>(
            () => SqliteOutboxSchema.ValidateAsync(factory)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies ensure followed by validate succeeds on a fresh database.
    /// </summary>
    [Fact]
    public async Task Schema_EnsureThenValidate_ShouldSucceed()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");

        await SqliteOutboxSchema.EnsureAsync(factory).ConfigureAwait(false);
        await SqliteOutboxSchema.ValidateAsync(factory).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies the initializer rejects a null registration.
    /// </summary>
    [Fact]
    public void Initializer_Ctor_WhenRegistrationNull_ShouldThrow()
    {
        Assert.Throws<ArgumentNullException>(() => new SqliteOutboxSchemaInitializer(null!));
    }

    /// <summary>
    ///     Verifies the initializer creates the schema when ensure is enabled.
    /// </summary>
    [Fact]
    public async Task Initializer_RunAsync_WithEnsureEnabled_ShouldCreateSchema()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var registration = new SqliteOutboxStoreRegistration(factory, new SqliteOutboxStoreOptions());
        var initializer = new SqliteOutboxSchemaInitializer(registration);

        await initializer.RunAsync(CancellationToken.None).ConfigureAwait(false);

        var store = new SqliteOutboxStore(factory);
        var counts = await store.GetStatusCountsAsync().ConfigureAwait(false);
        Assert.Empty(counts);
    }

    /// <summary>
    ///     Verifies the initializer is a no-op when both bootstrap flags are disabled.
    /// </summary>
    [Fact]
    public async Task Initializer_RunAsync_WithBothFlagsDisabled_ShouldDoNothing()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var options = new SqliteOutboxStoreOptions
        {
            EnsureSchemaCreationOnStartup = false,
            ValidateSchemaCreationOnStartup = false
        };
        var initializer = new SqliteOutboxSchemaInitializer(new SqliteOutboxStoreRegistration(factory, options));

        await initializer.RunAsync(CancellationToken.None).ConfigureAwait(false);

        await Assert.ThrowsAsync<SqliteSchemaDriftException>(
            () => SqliteOutboxSchema.ValidateAsync(factory)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies validate-only startup fails when the schema is missing.
    /// </summary>
    [Fact]
    public async Task Initializer_RunAsync_WithValidateOnlyAndMissingSchema_ShouldThrow()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var options = new SqliteOutboxStoreOptions { EnsureSchemaCreationOnStartup = false };
        var initializer = new SqliteOutboxSchemaInitializer(new SqliteOutboxStoreRegistration(factory, options));

        await Assert.ThrowsAsync<SqliteSchemaDriftException>(
            () => initializer.RunAsync(CancellationToken.None)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies the diagnostic probe rejects a null registration.
    /// </summary>
    [Fact]
    public void DiagnosticCheck_Ctor_WhenRegistrationNull_ShouldThrow()
    {
        Assert.Throws<ArgumentNullException>(() => new SqliteOutboxSchemaDiagnosticCheck(null!));
    }

    /// <summary>
    ///     Verifies the diagnostic probe reports its stable name.
    /// </summary>
    [Fact]
    public void DiagnosticCheck_Name_ShouldBeOutboxSqliteSchema()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var check = new SqliteOutboxSchemaDiagnosticCheck(
            new SqliteOutboxStoreRegistration(factory, new SqliteOutboxStoreOptions()));

        Assert.Equal("outbox.sqlite.schema", check.Name);
    }

    /// <summary>
    ///     Verifies the probe is healthy once the schema exists.
    /// </summary>
    [Fact]
    public async Task DiagnosticCheck_WhenSchemaCurrent_ShouldReportHealthy()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        var options = new SqliteOutboxStoreOptions();
        var check = new SqliteOutboxSchemaDiagnosticCheck(new SqliteOutboxStoreRegistration(factory, options));

        var result = await check.CheckAsync().ConfigureAwait(false);

        Assert.Equal(DiagnosticStatus.Healthy, result.Status);
        Assert.Equal("litebus_outbox_messages", result.Data?["tableName"]);
    }

    /// <summary>
    ///     Verifies the probe is unhealthy when the schema is missing.
    /// </summary>
    [Fact]
    public async Task DiagnosticCheck_WhenSchemaMissing_ShouldReportUnhealthy()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var check = new SqliteOutboxSchemaDiagnosticCheck(
            new SqliteOutboxStoreRegistration(factory, new SqliteOutboxStoreOptions()));

        var result = await check.CheckAsync().ConfigureAwait(false);

        Assert.Equal(DiagnosticStatus.Unhealthy, result.Status);
        Assert.Equal(0, result.Data?["actualVersion"]);
    }

    /// <summary>
    ///     Verifies a direct signal wakes a waiter before the polling interval elapses.
    /// </summary>
    [Fact]
    public async Task WorkSignal_Signal_ShouldWakeWaiter()
    {
        using var workSignal = new SqliteOutboxWorkSignal();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var stopwatch = Stopwatch.StartNew();
        var waiting = workSignal.WaitForWorkOrDelayAsync(TimeSpan.FromMinutes(1), cancellation.Token);

        await Task.Delay(TimeSpan.FromMilliseconds(150), cancellation.Token).ConfigureAwait(false);
        workSignal.Signal();
        await waiting.ConfigureAwait(false);
        stopwatch.Stop();

        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    ///     Verifies the commit listener completes and wakes a waiter.
    /// </summary>
    [Fact]
    public async Task WorkSignal_OnCommittedAsync_ShouldSignalWaiter()
    {
        using var workSignal = new SqliteOutboxWorkSignal();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var waiting = workSignal.WaitForWorkOrDelayAsync(TimeSpan.FromMinutes(1), cancellation.Token);

        await workSignal.OnCommittedAsync(cancellation.Token).ConfigureAwait(false);
        await waiting.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies waiting without work returns after the polling interval.
    /// </summary>
    [Fact]
    public async Task WorkSignal_WhenNoWork_ShouldReturnAfterPollInterval()
    {
        using var workSignal = new SqliteOutboxWorkSignal();

        await workSignal.WaitForWorkOrDelayAsync(TimeSpan.FromMilliseconds(50)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies synchronous and asynchronous disposal complete.
    /// </summary>
    [Fact]
    public async Task WorkSignal_Dispose_ShouldComplete()
    {
        using var first = new SqliteOutboxWorkSignal();
        first.Dispose();

        using var second = new SqliteOutboxWorkSignal();
        await second.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies the participant rejects null registrations and singleton stores.
    /// </summary>
    [Fact]
    public void Participant_Ctor_WhenArgumentsNull_ShouldThrow()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var registration = new SqliteOutboxStoreRegistration(factory, new SqliteOutboxStoreOptions());
        var singleton = new SqliteOutboxStore(factory);

        Assert.Throws<ArgumentNullException>(() => new SqliteTransactionalOutboxParticipant(
            null!, singleton, null, SqliteTransactionalWriteMode.RequireActiveTransaction));
        Assert.Throws<ArgumentNullException>(() => new SqliteTransactionalOutboxParticipant(
            registration, null!, null, SqliteTransactionalWriteMode.RequireActiveTransaction));
    }

    /// <summary>
    ///     Verifies resolving without an ambient transaction fails in require mode.
    /// </summary>
    [Fact]
    public void Participant_ResolveStore_WhenNoTransactionAndRequireMode_ShouldThrow()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var registration = new SqliteOutboxStoreRegistration(factory, new SqliteOutboxStoreOptions());
        var singleton = new SqliteOutboxStore(factory);
        var participant = new SqliteTransactionalOutboxParticipant(
            registration, singleton, null, SqliteTransactionalWriteMode.RequireActiveTransaction);

        Assert.Throws<InvalidOperationException>(() => participant.ResolveStore());
    }

    /// <summary>
    ///     Verifies immediate-commit mode falls back to the singleton store.
    /// </summary>
    [Fact]
    public void Participant_ResolveStore_WhenAllowImmediateCommit_ShouldReturnSingleton()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var registration = new SqliteOutboxStoreRegistration(factory, new SqliteOutboxStoreOptions());
        var singleton = new SqliteOutboxStore(factory);
        var participant = new SqliteTransactionalOutboxParticipant(
            registration, singleton, null, SqliteTransactionalWriteMode.AllowImmediateCommit);

        Assert.Same(singleton, participant.ResolveStore());
    }

    /// <summary>
    ///     Verifies an active ambient transaction resolves a bound store.
    /// </summary>
    [Fact]
    public async Task Participant_ResolveStore_WhenTransactionActive_ShouldReturnBoundStore()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        var singleton = new SqliteOutboxStore(factory);
        var lease = await factory.OpenConnectionAsync().ConfigureAwait(false);
        try
        {
            using var transaction = lease.Connection.BeginTransaction();
            var provider = new StubTransactionProvider(lease.Connection, transaction);
            var participant = new SqliteTransactionalOutboxParticipant(
                new SqliteOutboxStoreRegistration(factory, new SqliteOutboxStoreOptions()),
                singleton,
                provider,
                SqliteTransactionalWriteMode.RequireActiveTransaction);

            var bound = participant.ResolveStore();

            Assert.NotNull(bound);
            Assert.NotSame(singleton, bound);
        }
        finally
        {
            await lease.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies enqueueing without an envelope factory fails on every overload.
    /// </summary>
    [Fact]
    public async Task Participant_EnqueueAsync_WhenNoEnvelopeFactory_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        var singleton = new SqliteOutboxStore(factory);
        var participant = new SqliteTransactionalOutboxParticipant(
            new SqliteOutboxStoreRegistration(factory, new SqliteOutboxStoreOptions()),
            singleton,
            null,
            SqliteTransactionalWriteMode.AllowImmediateCommit);
        var item = new OutboxEnqueueItem<TestOutboxEvent> { Message = new TestOutboxEvent(Guid.NewGuid()) };

        await Assert.ThrowsAsync<InvalidOperationException>(() => participant.EnqueueAsync(item)).ConfigureAwait(false);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => participant.EnqueueAsync(OutboxEnqueueItem.From(new TestOutboxEvent(Guid.NewGuid())))).ConfigureAwait(false);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => participant.EnqueueBatchAsync([OutboxEnqueueItem.From(new TestOutboxEvent(Guid.NewGuid()))])).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies the participant writes through the envelope factory into the singleton store.
    /// </summary>
    [Fact]
    public async Task Participant_EnqueueAsync_WithFactory_ShouldPersistEnvelopes()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        var singleton = new SqliteOutboxStore(factory);
        var now = DateTimeOffset.UtcNow;
        var envelopeFactory = new StubEnvelopeFactory(() => CreateEnvelope(Guid.NewGuid(), now));
        var participant = new SqliteTransactionalOutboxParticipant(
            new SqliteOutboxStoreRegistration(factory, new SqliteOutboxStoreOptions()),
            singleton,
            null,
            SqliteTransactionalWriteMode.AllowImmediateCommit,
            envelopeFactory);

        var receipt = await participant.EnqueueAsync(
            new OutboxEnqueueItem<TestOutboxEvent> { Message = new TestOutboxEvent(Guid.NewGuid()) }).ConfigureAwait(false);
        var batch = await participant.EnqueueBatchAsync(
            [OutboxEnqueueItem.From(new TestOutboxEvent(Guid.NewGuid()))]).ConfigureAwait(false);

        Assert.NotNull(receipt);
        Assert.Single(batch);
        var counts = await singleton.GetStatusCountsAsync().ConfigureAwait(false);
        counts[OutboxStatus.Pending].Should().Be(2);
    }

    /// <summary>
    ///     Verifies the configuration exception preserves its message.
    /// </summary>
    [Fact]
    public void StorageConfigurationException_ShouldPreserveMessage()
    {
        var exception = new OutboxSqliteStorageConfigurationException("custom message");

        Assert.Equal("custom message", exception.Message);
    }

    /// <summary>
    ///     Verifies the canonical SQL paths point at the version-one scripts.
    /// </summary>
    [Fact]
    public void SchemaSqlPaths_ShouldPointAtVersionOneScripts()
    {
        Assert.EndsWith("outbox/v1/create.sql", SqliteOutboxSchemaSqlPaths.V1Create);
        Assert.EndsWith("outbox/v1/ensure_indexes.sql", SqliteOutboxSchemaSqlPaths.V1EnsureIndexes);
        Assert.NotEqual(SqliteOutboxSchemaSqlPaths.V1Create, SqliteOutboxSchemaSqlPaths.V1EnsureIndexes);
    }

    /// <summary>
    ///     Creates a pending envelope for one outbox row.
    /// </summary>
    /// <param name="messageId">The message identifier.</param>
    /// <param name="createdAt">The creation timestamp.</param>
    /// <param name="tenantId">The optional tenant identifier.</param>
    /// <param name="contractName">The optional contract name.</param>
    /// <param name="status">The envelope status.</param>
    /// <param name="attemptCount">The attempt count.</param>
    /// <param name="idempotencyKey">The optional idempotency key override.</param>
    /// <param name="visibleAfter">The optional visibility timestamp.</param>
    /// <param name="topic">The optional topic.</param>
    /// <returns>A pending envelope with a unique idempotency key.</returns>
    private static OutboxEnvelope CreateEnvelope(
        Guid messageId,
        DateTimeOffset createdAt,
        string? tenantId = null,
        string? contractName = null,
        OutboxStatus status = OutboxStatus.Pending,
        int attemptCount = 0,
        string? idempotencyKey = null,
        DateTimeOffset? visibleAfter = null,
        string? topic = null)
    {
        return new OutboxEnvelope
        {
            Id = messageId,
            ContractName = contractName ?? "tests.sqlite.outbox.sample.v1",
            ContractVersion = 1,
            Payload = """{"orderId":"1"}""",
            CreatedAt = createdAt,
            Status = status,
            AttemptCount = attemptCount,
            TenantId = tenantId,
            IdempotencyKey = idempotencyKey ?? $"sqlite-outbox:{messageId:N}",
            Topic = topic,
            VisibleAfter = visibleAfter
        };
    }

    /// <summary>
    ///     Leases one row and persists it as dead-lettered.
    /// </summary>
    /// <param name="store">The store under test.</param>
    /// <param name="messageId">The message identifier to dead-letter.</param>
    /// <param name="now">The reference timestamp.</param>
    /// <returns>A task that completes once the row is dead-lettered.</returns>
    private static async Task DeadLetterAsync(SqliteOutboxStore store, Guid messageId, DateTimeOffset now)
    {
        var leased = await store.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [messageId],
            LeaseOwner = "edge-helper",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);
        var envelope = Assert.Single(leased);
        var result = await store.PersistAsync(
            [envelope.AsDeadLettered(MessageFailure.FromError("helper", now))]).ConfigureAwait(false);
        Assert.Equal(1, result.AppliedCount);
    }

    /// <summary>
    ///     Leases one row and persists it as published at the supplied timestamp.
    /// </summary>
    /// <param name="store">The store under test.</param>
    /// <param name="messageId">The message identifier to publish.</param>
    /// <param name="publishedAt">The publication timestamp.</param>
    /// <returns>A task that completes once the row is published.</returns>
    private static async Task PublishAsync(SqliteOutboxStore store, Guid messageId, DateTimeOffset publishedAt)
    {
        var leased = await store.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [messageId],
            LeaseOwner = "edge-helper",
            Now = publishedAt,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);
        var envelope = Assert.Single(leased);
        var result = await store.PersistAsync([envelope.AsPublished(publishedAt)]).ConfigureAwait(false);
        Assert.Equal(1, result.AppliedCount);
    }

    /// <summary>
    ///     A test event published through the transactional participant.
    /// </summary>
    /// <param name="OrderId">The identifier used to verify delivery.</param>
    private sealed record TestOutboxEvent(Guid OrderId);

    /// <summary>
    ///     Supplies a fixed ambient SQLite connection and transaction.
    /// </summary>
    private sealed class StubTransactionProvider : ISqliteTransactionProvider
    {
        /// <summary>
        ///     The ambient connection returned to the participant.
        /// </summary>
        private readonly SqliteConnection? _connection;

        /// <summary>
        ///     The ambient transaction returned to the participant.
        /// </summary>
        private readonly SqliteTransaction? _transaction;

        /// <summary>
        ///     Initializes a new instance of the <see cref="StubTransactionProvider" /> class.
        /// </summary>
        /// <param name="connection">The ambient connection.</param>
        /// <param name="transaction">The ambient transaction.</param>
        public StubTransactionProvider(SqliteConnection? connection, SqliteTransaction? transaction)
        {
            _connection = connection;
            _transaction = transaction;
        }

        /// <inheritdoc />
        public bool TryGetCurrent([NotNullWhen(true)] out SqliteConnection? connection, [NotNullWhen(true)] out SqliteTransaction? transaction)
        {
            connection = _connection;
            transaction = _transaction;
            return connection is not null && transaction is not null;
        }
    }

    /// <summary>
    ///     Creates fixed outbox envelopes for participant tests.
    /// </summary>
    private sealed class StubEnvelopeFactory : IOutboxEnvelopeFactory
    {
        /// <summary>
        ///     The envelope source invoked for every creation call.
        /// </summary>
        private readonly Func<OutboxEnvelope> _create;

        /// <summary>
        ///     Initializes a new instance of the <see cref="StubEnvelopeFactory" /> class.
        /// </summary>
        /// <param name="create">The envelope source.</param>
        public StubEnvelopeFactory(Func<OutboxEnvelope> create)
        {
            _create = create;
        }

        /// <inheritdoc />
        public Task<OutboxEnvelope> CreateAsync<TEvent>(
            OutboxEnqueueItem<TEvent> item,
            CancellationToken cancellationToken = default)
            where TEvent : notnull
        {
            return Task.FromResult(_create());
        }

        /// <inheritdoc />
        public Task<OutboxEnvelope> CreateAsync(
            OutboxEnqueueItem item,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_create());
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<OutboxEnvelope>> CreateBatchAsync<TEvent>(
            IReadOnlyList<OutboxEnqueueItem<TEvent>> items,
            CancellationToken cancellationToken = default)
            where TEvent : notnull
        {
            return Task.FromResult<IReadOnlyList<OutboxEnvelope>>(items.Select(_ => _create()).ToArray());
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<OutboxEnvelope>> CreateBatchAsync(
            IReadOnlyList<OutboxEnqueueItem> items,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<OutboxEnvelope>>(items.Select(_ => _create()).ToArray());
        }
    }

    /// <summary>
    ///     Minimal in-memory dependency registry that records descriptors.
    /// </summary>
    private sealed class FakeDependencyRegistry : IDependencyRegistry
    {
        /// <summary>
        ///     Gets the descriptors recorded in registration order.
        /// </summary>
        public List<DependencyDescriptor> Descriptors { get; } = [];

        /// <inheritdoc />
        public int Count => Descriptors.Count;

        /// <inheritdoc />
        public void Register(DependencyDescriptor descriptor)
        {
            ArgumentNullException.ThrowIfNull(descriptor);
            Descriptors.Add(descriptor);
        }

        /// <inheritdoc />
        public void RegisterCollection(DependencyDescriptor descriptor)
        {
            ArgumentNullException.ThrowIfNull(descriptor);
            Descriptors.Add(descriptor);
        }

        /// <inheritdoc />
        public IEnumerator<DependencyDescriptor> GetEnumerator()
        {
            return Descriptors.GetEnumerator();
        }

        /// <inheritdoc />
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    /// <summary>
    ///     Minimal module configuration that records host registrations.
    /// </summary>
    private sealed class FakeModuleConfiguration : IModuleConfiguration
    {
        /// <summary>
        ///     Gets the backing dependency registry.
        /// </summary>
        public FakeDependencyRegistry Registry { get; } = new();

        /// <summary>
        ///     Gets the recorded startup task types.
        /// </summary>
        public List<Type> StartupTaskList { get; } = [];

        /// <summary>
        ///     Gets the recorded background service types.
        /// </summary>
        public List<Type> BackgroundServiceList { get; } = [];

        /// <summary>
        ///     Gets the recorded diagnostic probe descriptors.
        /// </summary>
        public List<DiagnosticCheckDescriptor> DiagnosticCheckList { get; } = [];

        /// <summary>
        ///     Gets the recorded composition validations.
        /// </summary>
        public List<Action> ValidationList { get; } = [];

        /// <summary>
        ///     Gets the recorded context objects by type.
        /// </summary>
        public Dictionary<Type, object> Contexts { get; } = new();

        /// <inheritdoc />
        public IDependencyRegistry DependencyRegistry => Registry;

        /// <inheritdoc />
        public IReadOnlyList<Type> StartupTasks => StartupTaskList;

        /// <inheritdoc />
        public IReadOnlyList<Type> BackgroundServices => BackgroundServiceList;

        /// <inheritdoc />
        public IReadOnlyList<DiagnosticCheckDescriptor> DiagnosticChecks => DiagnosticCheckList;

        /// <inheritdoc />
        public IReadOnlyList<Action> CompositionValidations => ValidationList;

        /// <inheritdoc />
        public void RegisterStartupTask(Type implementationType)
        {
            ArgumentNullException.ThrowIfNull(implementationType);
            StartupTaskList.Add(implementationType);
        }

        /// <inheritdoc />
        public void RegisterBackgroundService(Type implementationType)
        {
            ArgumentNullException.ThrowIfNull(implementationType);
            BackgroundServiceList.Add(implementationType);
        }

        /// <inheritdoc />
        public void RegisterDiagnosticCheck(Type implementationType, string name)
        {
            ArgumentNullException.ThrowIfNull(implementationType);
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            DiagnosticCheckList.Add(new DiagnosticCheckDescriptor(implementationType, name));
        }

        /// <inheritdoc />
        public void RegisterCompositionValidation(Action validate)
        {
            ArgumentNullException.ThrowIfNull(validate);
            ValidationList.Add(validate);
        }

        /// <inheritdoc />
        public T GetContext<T>()
            where T : class
        {
            return (T) Contexts[typeof(T)];
        }

        /// <inheritdoc />
        public void SetContext<T>(T context)
            where T : class
        {
            ArgumentNullException.ThrowIfNull(context);
            Contexts[typeof(T)] = context;
        }

        /// <inheritdoc />
        public bool TryGetContext<T>(out T? context)
            where T : class
        {
            if (Contexts.TryGetValue(typeof(T), out var value))
            {
                context = (T) value;
                return true;
            }

            context = null;
            return false;
        }

        /// <inheritdoc />
        public T GetOrCreateContext<T>(Func<T> factory)
            where T : class
        {
            ArgumentNullException.ThrowIfNull(factory);
            if (!Contexts.TryGetValue(typeof(T), out var value))
            {
                value = factory() ?? throw new InvalidOperationException("Factory returned null.");
                Contexts[typeof(T)] = value;
            }

            return (T) value;
        }
    }
}
