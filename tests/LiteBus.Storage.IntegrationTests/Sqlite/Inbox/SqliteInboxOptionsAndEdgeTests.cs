using System.Diagnostics.CodeAnalysis;
using LiteBus.Inbox;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Storage.Sqlite;
using LiteBus.Inbox.Storage.Sqlite.Exceptions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Inbox;

/// <summary>
///     Verifies SQLite inbox store options, builders, schema, registration, diagnostics, leases, retention, queries, and edge cases.
/// </summary>
public sealed class SqliteInboxOptionsAndEdgeTests : IClassFixture<SqliteInboxTestFixture>
{
    /// <summary>
    ///     Gets the UTC-second baseline used for deterministic inbox timestamps.
    /// </summary>
    private static readonly DateTimeOffset BaseTime = DateTimeOffset.FromUnixTimeSeconds(
        DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly SqliteInboxTestFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteInboxOptionsAndEdgeTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public SqliteInboxOptionsAndEdgeTests(SqliteInboxTestFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>
    ///     Verifies that default inbox store options expose the expected table name and startup flags.
    /// </summary>
    /// <returns>A task that completes after the defaults are asserted.</returns>
    [Fact]
    public async Task Options_Defaults_ShouldExposeExpectedTableNameAndStartupFlags()
    {
        var options = new SqliteInboxStoreOptions();

        options.TableName.Should().Be("litebus_inbox_messages");
        options.EnsureSchemaCreationOnStartup.Should().BeTrue();
        options.ValidateSchemaCreationOnStartup.Should().BeTrue();
        options.UseWorkSignal.Should().BeTrue();
        options.TerminalRetention.Should().BeNull();
        options.MetadataTableName.Should().Be("litebus_schema_versions");
        options.ValidateIndexesOnStartup.Should().BeTrue();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that inbox store option copy expressions preserve table names while toggling flags.
    /// </summary>
    /// <returns>A task that completes after the copied options are asserted.</returns>
    [Fact]
    public async Task Options_WithExpressions_ShouldPreserveTableNamesWhileTogglingFlags()
    {
        var options = new SqliteInboxStoreOptions { TableName = "custom_inbox" };

        var updated = options with
        {
            EnsureSchemaCreationOnStartup = false,
            ValidateSchemaCreationOnStartup = false,
            UseWorkSignal = false,
            TerminalRetention = TimeSpan.FromDays(7)
        };

        updated.TableName.Should().Be("custom_inbox");
        updated.EnsureSchemaCreationOnStartup.Should().BeFalse();
        updated.ValidateSchemaCreationOnStartup.Should().BeFalse();
        updated.UseWorkSignal.Should().BeFalse();
        updated.TerminalRetention.Should().Be(TimeSpan.FromDays(7));

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the inbox module builder exposes enabled schema initialization by default.
    /// </summary>
    /// <returns>A task that completes after the builder defaults are asserted.</returns>
    [Fact]
    public async Task Builder_Defaults_ShouldExposeSchemaInitializationAndRequireTransaction()
    {
        var builder = new SqliteInboxModuleBuilder();

        builder.EnableSchemaInitialization.Should().BeTrue();
        builder.EnableAmbientTransactionProviderRegistration.Should().BeFalse();
        builder.TransactionalWriteMode.Should().Be(SqliteTransactionalWriteMode.RequireActiveTransaction);
        builder.ConnectionFactory.Should().BeNull();
        builder.Options.TableName.Should().Be("litebus_inbox_messages");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that using a null connection factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Builder_UseConnectionFactory_ShouldThrowWhenFactoryIsNull()
    {
        var builder = new SqliteInboxModuleBuilder();
        var act = () => builder.UseConnectionFactory(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that using a null or whitespace connection string fails.
    /// </summary>
    /// <param name="connectionString">The invalid connection string.</param>
    /// <returns>A task that completes after the guard is asserted.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Builder_UseConnectionString_ShouldThrowWhenNullOrWhitespace(string? connectionString)
    {
        var builder = new SqliteInboxModuleBuilder();
        var act = () => builder.UseConnectionString(connectionString!);

        act.Should().Throw<ArgumentException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that using a null existing connection fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Builder_UseExistingConnection_ShouldThrowWhenConnectionIsNull()
    {
        var builder = new SqliteInboxModuleBuilder();
        var act = () => builder.UseExistingConnection(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that using null store options fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Builder_UseOptions_ShouldThrowWhenOptionsIsNull()
    {
        var builder = new SqliteInboxModuleBuilder();
        var act = () => builder.UseOptions(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that builder connection and option helpers chain on the same instance.
    /// </summary>
    /// <returns>A task that completes after chaining is asserted.</returns>
    [Fact]
    public async Task Builder_Helpers_ShouldChainOnTheSameInstance()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);

        var builder = new SqliteInboxModuleBuilder();

        builder.UseConnectionFactory(factory).Should().BeSameAs(builder);
        builder.UseConnectionString("Data Source=:memory:").Should().BeSameAs(builder);
        builder.UseOptions(new SqliteInboxStoreOptions()).Should().BeSameAs(builder);
        builder.DisableSchemaInitialization().Should().BeSameAs(builder);
        builder.EnsureSchemaCreationOnStartup().Should().BeSameAs(builder);
        builder.EnableAmbientTransactionProvider().Should().BeSameAs(builder);
        builder.EnableAmbientTransactionProvider(SqliteTransactionalWriteMode.AllowImmediateCommit).Should().BeSameAs(builder);

        using var connection = new SqliteConnection("Data Source=:memory:");
        builder.UseExistingConnection(connection).Should().BeSameAs(builder);
    }

    /// <summary>
    ///     Verifies that disabling schema initialization and enabling ambient transactions update builder state.
    /// </summary>
    /// <returns>A task that completes after the flags are asserted.</returns>
    [Fact]
    public async Task Builder_Flags_ShouldUpdateSchemaAndAmbientState()
    {
        var builder = new SqliteInboxModuleBuilder();

        builder.DisableSchemaInitialization();
        builder.EnableAmbientTransactionProvider(SqliteTransactionalWriteMode.AllowImmediateCommit);

        builder.EnableSchemaInitialization.Should().BeFalse();
        builder.EnableAmbientTransactionProviderRegistration.Should().BeTrue();
        builder.TransactionalWriteMode.Should().Be(SqliteTransactionalWriteMode.AllowImmediateCommit);

        builder.EnsureSchemaCreationOnStartup();
        builder.Options.EnsureSchemaCreationOnStartup.Should().BeTrue();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that calling the SQLite inbox extension without a builder fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task UseSqliteStorage_ShouldThrowWhenBuilderIsNull()
    {
        var act = () => ((InboxModuleBuilder) null!).UseSqliteStorage(_ => { });

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that calling the SQLite inbox extension without configuration fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task UseSqliteStorage_ShouldThrowWhenConfigureIsNull()
    {
        var builder = new InboxModuleBuilder();
        var act = () => builder.UseSqliteStorage(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the SQLite inbox extension registers a storage child module.
    /// </summary>
    /// <returns>A task that completes after the child module is asserted.</returns>
    [Fact]
    public async Task UseSqliteStorage_ShouldRegisterStorageChildModule()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);

        var builder = new InboxModuleBuilder();
        builder.UseSqliteStorage(sqlite => sqlite.UseConnectionFactory(factory));

        builder.IsStorageConfigured.Should().BeTrue();
        builder.CollectSubModules().Should().ContainSingle(module => module is SqliteInboxModule);

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that registering SQLite inbox storage twice conflicts.
    /// </summary>
    /// <returns>A task that completes after the conflict is asserted.</returns>
    [Fact]
    public async Task UseSqliteStorage_WhenCalledTwice_ShouldThrowConflict()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);

        var builder = new InboxModuleBuilder();
        builder.UseSqliteStorage(sqlite => sqlite.UseConnectionFactory(factory));

        var act = () => builder.UseSqliteStorage(sqlite => sqlite.UseConnectionFactory(factory));

        act.Should().Throw<DurableStorageConfigurationException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that creating an inbox SQLite module without a builder action fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Module_ShouldThrowWhenBuilderIsNull()
    {
        var act = () => new SqliteInboxModule(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that building an inbox SQLite module without configuration fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Module_Build_ShouldThrowWhenConfigurationIsNull()
    {
        var module = new SqliteInboxModule(_ => { });
        var act = () => module.Build(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that composing the inbox SQLite module without a connection reports configuration failure.
    /// </summary>
    /// <returns>A task that completes after the missing connection is reported.</returns>
    [Fact]
    public async Task Module_BuildWithoutConnection_ShouldThrowStorageConfigurationError()
    {
        var services = new ServiceCollection();
        var act = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddInbox(inbox =>
            {
                inbox.UseSqliteStorage(sqlite =>
                {
                    sqlite.UseOptions(new SqliteInboxStoreOptions());
                    sqlite.DisableSchemaInitialization();
                });
            });
        });

        act.Should().Throw<InboxSqliteStorageConfigurationException>()
            .WithMessage("*connection factory*");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the inbox store registration exposes its factory and options.
    /// </summary>
    /// <returns>A task that completes after the registration is asserted.</returns>
    [Fact]
    public async Task Registration_ShouldExposeFactoryAndOptions()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);

        var options = new SqliteInboxStoreOptions();
        var registration = new SqliteInboxStoreRegistration(factory, options);

        registration.ConnectionFactory.Should().BeSameAs(factory);
        registration.Options.Should().BeSameAs(options);

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that creating a registration without a factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Registration_ShouldThrowWhenFactoryIsNull()
    {
        var act = () => new SqliteInboxStoreRegistration(null!, new SqliteInboxStoreOptions());

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that creating a registration without options fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Registration_ShouldThrowWhenOptionsAreNull()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);

        var act = () => new SqliteInboxStoreRegistration(factory, null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that composing inbox SQLite storage resolves the store and its registration.
    /// </summary>
    /// <returns>A task that completes after composition is asserted.</returns>
    [Fact]
    public async Task Module_Compose_ShouldResolveStoreAndRegistration()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);

        var services = new ServiceCollection();
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddInbox(inbox =>
            {
                inbox.UseSqliteStorage(sqlite =>
                {
                    sqlite.UseConnectionFactory(_fixture.CreateConnectionFactory());
                    sqlite.DisableSchemaInitialization();
                });
            });
        });

        var provider = services.BuildServiceProvider();
        await using var configuredProvider = provider.ConfigureAwait(false);
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<SqliteInboxStoreRegistration>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<SqliteInboxStore>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<IInboxStore>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<IInboxOperationsStore>().Should().NotBeNull();
    }

    /// <summary>
    ///     Verifies that canonical inbox SQL paths expose repository-relative versioned scripts.
    /// </summary>
    /// <returns>A task that completes after the paths are asserted.</returns>
    [Fact]
    public async Task SchemaSqlPaths_ShouldExposeRepositoryRelativeVersionedScripts()
    {
        SqliteInboxSchemaSqlPaths.V1Create.Should().Be("src/LiteBus.Inbox.Storage.Sqlite/Sql/inbox/v1/create.sql");
        SqliteInboxSchemaSqlPaths.V1EnsureIndexes.Should().Be("src/LiteBus.Inbox.Storage.Sqlite/Sql/inbox/v1/ensure_indexes.sql");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that inbox schema metadata exposes the current version and SQL files.
    /// </summary>
    /// <returns>A task that completes after the metadata is asserted.</returns>
    [Fact]
    public async Task Schema_Metadata_ShouldExposeCurrentVersionAndSqlFiles()
    {
        SqliteInboxSchema.CurrentSchemaVersion.Should().Be(1);
        SqliteInboxSchema.SqlFiles.Should().HaveCount(2);

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the inbox create script renders default and custom table names.
    /// </summary>
    /// <returns>A task that completes after both scripts are asserted.</returns>
    [Fact]
    public async Task Schema_GetCreateScript_ShouldRenderDefaultAndCustomTableNames()
    {
        var defaults = SqliteInboxSchema.GetCreateScript();

        defaults.Should().Contain("\"litebus_inbox_messages\"");

        var custom = new SqliteInboxStoreOptions { TableName = "custom_inbox_messages" };
        var rendered = SqliteInboxSchema.GetCreateScript(custom);

        rendered.Should().Contain("\"custom_inbox_messages\"");
        rendered.Should().NotContain("\"litebus_inbox_messages\"");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that ensuring the inbox schema without a factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Schema_EnsureAsync_ShouldThrowWhenFactoryIsNull()
    {
        var act = async () => await SqliteInboxSchema.EnsureAsync(null!).ConfigureAwait(false);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating the inbox schema without a factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Schema_ValidateAsync_ShouldThrowWhenFactoryIsNull()
    {
        var act = async () => await SqliteInboxSchema.ValidateAsync(null!).ConfigureAwait(false);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that ensuring then validating the default inbox schema succeeds.
    /// </summary>
    /// <returns>A task that completes after ensure and validate succeed.</returns>
    [Fact]
    public async Task Schema_EnsureThenValidate_ShouldSucceed()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);

        var options = new SqliteInboxStoreOptions();

        await SqliteInboxSchema.EnsureAsync(factory, options).ConfigureAwait(false);
        await SqliteInboxSchema.ValidateAsync(factory, options).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating a missing inbox schema reports drift.
    /// </summary>
    /// <returns>A task that completes after drift is reported.</returns>
    [Fact]
    public async Task Schema_ValidateWithoutEnsure_ShouldThrowDrift()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");
        await using var configuredFactory = factory.ConfigureAwait(false);

        var act = async () => await SqliteInboxSchema.ValidateAsync(factory, new SqliteInboxStoreOptions()).ConfigureAwait(false);

        await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that custom inbox table names are created and validated.
    /// </summary>
    /// <returns>A task that completes after custom tables are validated.</returns>
    [Fact]
    public async Task Schema_EnsureWithCustomTableName_ShouldValidate()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);

        var options = new SqliteInboxStoreOptions { TableName = "edge_inbox_messages" };

        await SqliteInboxSchema.EnsureAsync(factory, options).ConfigureAwait(false);
        await SqliteInboxSchema.ValidateAsync(factory, options).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that constructing an inbox schema initializer without registration fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Initializer_ShouldThrowWhenRegistrationIsNull()
    {
        var act = () => new SqliteInboxSchemaInitializer(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the initializer creates the inbox schema when ensure is enabled.
    /// </summary>
    /// <returns>A task that completes after the schema is validated.</returns>
    [Fact]
    public async Task Initializer_RunWithEnsureEnabled_ShouldCreateSchema()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");
        await using var configuredFactory = factory.ConfigureAwait(false);

        var options = new SqliteInboxStoreOptions();
        var registration = new SqliteInboxStoreRegistration(factory, options);
        var initializer = new SqliteInboxSchemaInitializer(registration);

        await initializer.RunAsync(CancellationToken.None).ConfigureAwait(false);
        await SqliteInboxSchema.ValidateAsync(factory, options).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the initializer does nothing when ensure and validate are disabled.
    /// </summary>
    /// <returns>A task that completes after the disabled run succeeds without tables.</returns>
    [Fact]
    public async Task Initializer_RunWithEnsureAndValidateDisabled_ShouldDoNothing()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");
        await using var configuredFactory = factory.ConfigureAwait(false);

        var options = new SqliteInboxStoreOptions
        {
            EnsureSchemaCreationOnStartup = false,
            ValidateSchemaCreationOnStartup = false
        };
        var registration = new SqliteInboxStoreRegistration(factory, options);
        var initializer = new SqliteInboxSchemaInitializer(registration);

        await initializer.RunAsync(CancellationToken.None).ConfigureAwait(false);

        var act = async () => await SqliteInboxSchema.ValidateAsync(factory, new SqliteInboxStoreOptions()).ConfigureAwait(false);
        await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the initializer validates when validation is enabled but tables are missing.
    /// </summary>
    /// <returns>A task that completes after the missing schema is reported.</returns>
    [Fact]
    public async Task Initializer_RunWithValidateOnlyAndMissingSchema_ShouldThrowDrift()
    {
        var factory = new SqliteConnectionFactory("Data Source=:memory:");
        await using var configuredFactory = factory.ConfigureAwait(false);

        var options = new SqliteInboxStoreOptions
        {
            EnsureSchemaCreationOnStartup = false,
            ValidateSchemaCreationOnStartup = true
        };
        var registration = new SqliteInboxStoreRegistration(factory, options);
        var initializer = new SqliteInboxSchemaInitializer(registration);

        var act = async () => await initializer.RunAsync(CancellationToken.None).ConfigureAwait(false);

        await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that constructing an inbox diagnostic check without registration fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task DiagnosticCheck_ShouldThrowWhenRegistrationIsNull()
    {
        var act = () => new SqliteInboxSchemaDiagnosticCheck(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the inbox diagnostic check exposes its stable probe name.
    /// </summary>
    /// <returns>A task that completes after the name is asserted.</returns>
    [Fact]
    public async Task DiagnosticCheck_Name_ShouldBeStableProbeName()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);

        var check = new SqliteInboxSchemaDiagnosticCheck(
            new SqliteInboxStoreRegistration(factory, new SqliteInboxStoreOptions()));

        check.Name.Should().Be("inbox.sqlite.schema");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the inbox diagnostic check reports healthy after ensure and unhealthy without schema.
    /// </summary>
    /// <returns>A task that completes after both probe results are asserted.</returns>
    [Fact]
    public async Task DiagnosticCheck_ShouldReportHealthyAfterEnsureAndUnhealthyWithoutSchema()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);

        var options = new SqliteInboxStoreOptions();
        await SqliteInboxSchema.EnsureAsync(factory, options).ConfigureAwait(false);
        var healthy = new SqliteInboxSchemaDiagnosticCheck(new SqliteInboxStoreRegistration(factory, options));

        var healthyResult = await healthy.CheckAsync().ConfigureAwait(false);

        healthyResult.Status.Should().Be(DiagnosticStatus.Healthy);
        healthyResult.Data.Should().ContainKey("component");
        healthyResult.Data.Should().ContainKey("tableName");

        var missingFactory = new SqliteConnectionFactory("Data Source=:memory:");
        await using var configuredMissing = missingFactory.ConfigureAwait(false);
        var unhealthy = new SqliteInboxSchemaDiagnosticCheck(
            new SqliteInboxStoreRegistration(missingFactory, new SqliteInboxStoreOptions()));

        var unhealthyResult = await unhealthy.CheckAsync().ConfigureAwait(false);

        unhealthyResult.Status.Should().Be(DiagnosticStatus.Unhealthy);
    }

    /// <summary>
    ///     Verifies that creating an inbox store without a factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Store_Ctor_ShouldThrowWhenFactoryIsNull()
    {
        var act = () => new SqliteInboxStore(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the inbox store rejects null envelopes and cancelled operations.
    /// </summary>
    /// <returns>A task that completes after the guards are asserted.</returns>
    [Fact]
    public async Task Store_ArgumentGuards_ShouldRejectNullAndCancelledOperations()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync().ConfigureAwait(false);

        var nullAdd = async () => await store.AddAsync(null!).ConfigureAwait(false);
        var nullBatch = async () => await store.AddBatchAsync(null!).ConfigureAwait(false);
        var nullRequeue = async () => await store.RequeueAsync((IReadOnlyList<Guid>) null!).ConfigureAwait(false);
        var nullQueryFilter = async () => await store.QueryAsync(null!, new InboxMessagePageRequest()).ConfigureAwait(false);
        var nullQueryPage = async () => await store.QueryAsync(new InboxMessageFilter(), null!).ConfigureAwait(false);
        var nullPurge = async () => await store.PurgeAsync(null!).ConfigureAwait(false);
        var nullLease = async () => await store.LeasePendingAsync(null!).ConfigureAwait(false);
        var nullRenew = async () => await store.RenewLeaseAsync(null!).ConfigureAwait(false);
        var nullRelease = async () => await store.ReleaseLeaseAsync(null!).ConfigureAwait(false);
        var nullPersist = async () => await store.PersistAsync(null!).ConfigureAwait(false);
        var cancelledAdd = async () => await store.AddAsync(CreateEnvelope(Guid.NewGuid()), cancelled.Token).ConfigureAwait(false);
        var cancelledQuery = async () => await store.QueryAsync(new InboxMessageFilter(), new InboxMessagePageRequest(), cancelled.Token).ConfigureAwait(false);

        await nullAdd.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        await nullBatch.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        await nullRequeue.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        await nullQueryFilter.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        await nullQueryPage.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        await nullPurge.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        await nullLease.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        await nullRenew.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        await nullRelease.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        await nullPersist.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        await cancelledAdd.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
        await cancelledQuery.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that adding one envelope inserts a new row and replaying the same identifier returns the stored row.
    /// </summary>
    /// <returns>A task that completes after acceptance and deduplication are asserted.</returns>
    [Fact]
    public async Task AddAsync_ShouldAcceptThenReturnExistingOnReplay()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);
        var messageId = Guid.NewGuid();

        var first = await store.AddAsync(CreateEnvelope(messageId)).ConfigureAwait(false);
        first.Outcome.Should().Be(InboxAcceptOutcome.Accepted);

        var replay = await store.AddAsync(CreateEnvelope(messageId)).ConfigureAwait(false);
        replay.Outcome.Should().Be(InboxAcceptOutcome.AlreadyAccepted);
        replay.Envelope.Id.Should().Be(messageId);
    }

    /// <summary>
    ///     Verifies that repeating an idempotency key collapses onto the original row.
    /// </summary>
    /// <returns>A task that completes after idempotency deduplication is asserted.</returns>
    [Fact]
    public async Task AddAsync_WithRepeatedIdempotencyKey_ShouldDeduplicate()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        var first = await store.AddAsync(CreateEnvelope(Guid.NewGuid(), idempotencyKey: "edge-key-1")).ConfigureAwait(false);
        var second = await store.AddAsync(CreateEnvelope(Guid.NewGuid(), idempotencyKey: "edge-key-1")).ConfigureAwait(false);

        first.Outcome.Should().Be(InboxAcceptOutcome.Accepted);
        second.Outcome.Should().Be(InboxAcceptOutcome.AlreadyAccepted);
        second.Envelope.Id.Should().Be(first.Envelope.Id);
    }

    /// <summary>
    ///     Verifies that reusing a message identifier across tenants conflicts.
    /// </summary>
    /// <returns>A task that completes after the cross-tenant conflict is asserted.</returns>
    [Fact]
    public async Task AddAsync_WithSameIdAcrossTenants_ShouldThrowConflict()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);
        var messageId = Guid.NewGuid();

        await store.AddAsync(CreateEnvelope(messageId, tenantId: "tenant-a")).ConfigureAwait(false);

        var act = () => store.AddAsync(CreateEnvelope(messageId, tenantId: "tenant-b"));

        await act.Should().ThrowAsync<IdempotencyConflictException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that unscoped tenant variants compare equal instead of conflicting.
    /// </summary>
    /// <returns>A task that completes after unscoped deduplication is asserted.</returns>
    [Fact]
    public async Task AddAsync_WhenTenantsAreUnscopedVariants_ShouldReturnExisting()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);
        var messageId = Guid.NewGuid();

        await store.AddAsync(CreateEnvelope(messageId, tenantId: null)).ConfigureAwait(false);
        var replay = await store.AddAsync(CreateEnvelope(messageId, tenantId: "   ")).ConfigureAwait(false);

        replay.Outcome.Should().Be(InboxAcceptOutcome.AlreadyAccepted);
    }

    /// <summary>
    ///     Verifies that strict conflict mode rejects a duplicate idempotency key with different content.
    /// </summary>
    /// <returns>A task that completes after the strict conflict is asserted.</returns>
    [Fact]
    public async Task AddAsync_WithStrictConflictAndDifferentPayload_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), idempotencyKey: "strict-key")).ConfigureAwait(false);

        var conflicting = CreateEnvelope(Guid.NewGuid(), idempotencyKey: "strict-key", payload: """{"orderId":"2"}""") with
        {
            IdempotencyConflictMode = IdempotencyConflictMode.Strict
        };

        var act = () => store.AddAsync(conflicting);

        await act.Should().ThrowAsync<IdempotencyConflictException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that strict conflict mode returns the stored row when the submission matches exactly.
    /// </summary>
    /// <returns>A task that completes after the strict match is asserted.</returns>
    [Fact]
    public async Task AddAsync_WithStrictConflictAndSameSubmission_ShouldReturnExisting()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);
        var messageId = Guid.NewGuid();

        var envelope = CreateEnvelope(messageId, idempotencyKey: "strict-same");
        await store.AddAsync(envelope).ConfigureAwait(false);

        var replay = await store.AddAsync(envelope with { IdempotencyConflictMode = IdempotencyConflictMode.Strict }).ConfigureAwait(false);

        replay.Outcome.Should().Be(InboxAcceptOutcome.AlreadyAccepted);
        replay.Envelope.Id.Should().Be(messageId);
    }

    /// <summary>
    ///     Verifies that adding an empty batch returns an empty result without touching storage.
    /// </summary>
    /// <returns>A task that completes after the empty batch is asserted.</returns>
    [Fact]
    public async Task AddBatchAsync_WithEmptyBatch_ShouldReturnEmpty()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        var results = await store.AddBatchAsync([]).ConfigureAwait(false);

        results.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies that a batch with repeated idempotency keys deduplicates onto the first row.
    /// </summary>
    /// <returns>A task that completes after batch deduplication is asserted.</returns>
    [Fact]
    public async Task AddBatchAsync_WithRepeatedKey_ShouldDeduplicateWithinBatch()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        var results = await store.AddBatchAsync(
            [
                CreateEnvelope(Guid.NewGuid(), idempotencyKey: "batch-key"),
                CreateEnvelope(Guid.NewGuid(), idempotencyKey: "batch-key")
            ]).ConfigureAwait(false);

        results.Should().HaveCount(2);
        results[0].Outcome.Should().Be(InboxAcceptOutcome.Accepted);
        results[1].Outcome.Should().Be(InboxAcceptOutcome.AlreadyAccepted);
        results[1].Envelope.Id.Should().Be(results[0].Envelope.Id);
    }

    /// <summary>
    ///     Verifies that leasing rejects invalid batch size, owner, duration, and cancelled tokens.
    /// </summary>
    /// <returns>A task that completes after the lease guards are asserted.</returns>
    [Fact]
    public async Task LeasePendingAsync_WithInvalidArguments_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync().ConfigureAwait(false);

        var zeroBatch = async () => await store.LeasePendingAsync(CreateLeaseRequest(batchSize: 0)).ConfigureAwait(false);
        var emptyOwner = async () => await store.LeasePendingAsync(CreateLeaseRequest(leaseOwner: "   ")).ConfigureAwait(false);
        var zeroDuration = async () => await store.LeasePendingAsync(CreateLeaseRequest(leaseDuration: TimeSpan.Zero)).ConfigureAwait(false);
        var cancelledLease = async () => await store.LeasePendingAsync(CreateLeaseRequest(), cancelled.Token).ConfigureAwait(false);

        await zeroBatch.Should().ThrowAsync<ArgumentOutOfRangeException>().ConfigureAwait(false);
        await emptyOwner.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
        await zeroDuration.Should().ThrowAsync<ArgumentOutOfRangeException>().ConfigureAwait(false);
        await cancelledLease.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that leasing an empty inbox returns no envelopes.
    /// </summary>
    /// <returns>A task that completes after the empty lease is asserted.</returns>
    [Fact]
    public async Task LeasePendingAsync_WithNoRows_ShouldReturnEmpty()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        var leased = await store.LeasePendingAsync(CreateLeaseRequest()).ConfigureAwait(false);

        leased.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies that leasing claims pending rows and increments attempt counts.
    /// </summary>
    /// <returns>A task that completes after the lease is asserted.</returns>
    [Fact]
    public async Task LeasePendingAsync_WithPendingRows_ShouldClaimBatch()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        await store.AddBatchAsync([CreateEnvelope(Guid.NewGuid()), CreateEnvelope(Guid.NewGuid())]).ConfigureAwait(false);

        var leased = await store.LeasePendingAsync(CreateLeaseRequest(batchSize: 2, leaseOwner: "edge-worker")).ConfigureAwait(false);

        leased.Should().HaveCount(2);
        leased.Should().OnlyContain(envelope => envelope.LeaseOwner == "edge-worker");
        leased.Should().OnlyContain(envelope => envelope.Status == InboxStatus.Processing);
        leased.Should().OnlyContain(envelope => envelope.AttemptCount == 1);
    }

    /// <summary>
    ///     Verifies that leasing respects tenant isolation and future visibility windows.
    /// </summary>
    /// <returns>A task that completes after tenant and visibility filtering are asserted.</returns>
    [Fact]
    public async Task LeasePendingAsync_WithTenantAndVisibility_ShouldFilterRows()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), tenantId: "tenant-a")).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), tenantId: "tenant-b")).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), visibleAfter: DateTimeOffset.UtcNow.AddHours(1))).ConfigureAwait(false);

        var tenantLease = await store.LeasePendingAsync(CreateLeaseRequest(leaseOwner: "tenant-worker", tenantId: "tenant-a")).ConfigureAwait(false);

        tenantLease.Should().HaveCount(1);
        tenantLease[0].TenantId.Should().Be("tenant-a");
    }

    /// <summary>
    ///     Verifies that renewing and releasing leases validate arguments and match owner and generation.
    /// </summary>
    /// <returns>A task that completes after lease renewal and release are asserted.</returns>
    [Fact]
    public async Task RenewAndReleaseLease_WithGuardsAndMismatch_ShouldBehave()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        await store.AddAsync(CreateEnvelope(Guid.NewGuid())).ConfigureAwait(false);
        var leased = await store.LeasePendingAsync(CreateLeaseRequest(leaseOwner: "owner-1")).ConfigureAwait(false);
        leased.Should().HaveCount(1);
        var envelope = leased[0];

        var nullRenew = async () => await store.RenewLeaseAsync(null!).ConfigureAwait(false);
        var emptyOwnerRenew = async () => await store.RenewLeaseAsync(
            new LeaseRenewalRequest(envelope.Id, "   ", envelope.LeaseGeneration, TimeSpan.FromMinutes(5), DateTimeOffset.UtcNow.AddMinutes(5))).ConfigureAwait(false);
        var zeroDurationRenew = async () => await store.RenewLeaseAsync(
            new LeaseRenewalRequest(envelope.Id, envelope.LeaseOwner!, envelope.LeaseGeneration, TimeSpan.Zero, DateTimeOffset.UtcNow)).ConfigureAwait(false);
        var nullRelease = async () => await store.ReleaseLeaseAsync(null!).ConfigureAwait(false);

        await nullRenew.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        await emptyOwnerRenew.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
        await zeroDurationRenew.Should().ThrowAsync<ArgumentOutOfRangeException>().ConfigureAwait(false);
        await nullRelease.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);

        var unknownRenew = await store.RenewLeaseAsync(
            new LeaseRenewalRequest(Guid.NewGuid(), "owner-1", 0, TimeSpan.FromMinutes(5), DateTimeOffset.UtcNow.AddMinutes(5))).ConfigureAwait(false);
        unknownRenew.Should().BeFalse();

        var renewed = await store.RenewLeaseAsync(
            new LeaseRenewalRequest(envelope.Id, envelope.LeaseOwner!, envelope.LeaseGeneration, TimeSpan.FromMinutes(5), DateTimeOffset.UtcNow.AddMinutes(5))).ConfigureAwait(false);
        renewed.Should().BeTrue();

        var wrongOwnerRelease = await store.ReleaseLeaseAsync(
            new LeaseReleaseRequest(envelope.Id, "other-owner", envelope.LeaseGeneration)).ConfigureAwait(false);
        wrongOwnerRelease.Should().BeFalse();

        var released = await store.ReleaseLeaseAsync(
            new LeaseReleaseRequest(envelope.Id, envelope.LeaseOwner!, envelope.LeaseGeneration)).ConfigureAwait(false);
        released.Should().BeTrue();
    }

    /// <summary>
    ///     Verifies that persisting rejects empty batches, invalid statuses, and lease mismatches.
    /// </summary>
    /// <returns>A task that completes after persist edge cases are asserted.</returns>
    [Fact]
    public async Task PersistAsync_WithEdgeCases_ShouldApplyOrSkip()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        var empty = await store.PersistAsync([]).ConfigureAwait(false);
        empty.AppliedCount.Should().Be(0);
        empty.SkippedCount.Should().Be(0);

        await store.AddAsync(CreateEnvelope(Guid.NewGuid())).ConfigureAwait(false);
        var leased = await store.LeasePendingAsync(CreateLeaseRequest()).ConfigureAwait(false);
        var invalid = leased[0] with { Status = InboxStatus.Pending };

        var invalidPersist = () => store.PersistAsync([invalid]);

        await invalidPersist.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

        var completed = leased[0].AsCompleted(DateTimeOffset.UtcNow);
        var result = await store.PersistAsync([completed]).ConfigureAwait(false);
        result.AppliedCount.Should().Be(1);
        result.SkippedCount.Should().Be(0);

        var staleRetry = await store.PersistAsync([completed]).ConfigureAwait(false);
        staleRetry.AppliedCount.Should().Be(0);
        staleRetry.SkippedCount.Should().Be(1);
    }

    /// <summary>
    ///     Verifies that failed and dead-lettered outcomes persist retry and dead-letter metadata.
    /// </summary>
    /// <returns>A task that completes after failure persistence is asserted.</returns>
    [Fact]
    public async Task PersistAsync_WithFailedAndDeadLettered_ShouldPersist()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        await store.AddBatchAsync([CreateEnvelope(Guid.NewGuid()), CreateEnvelope(Guid.NewGuid())]).ConfigureAwait(false);
        var leased = await store.LeasePendingAsync(CreateLeaseRequest(batchSize: 2)).ConfigureAwait(false);
        leased.Should().HaveCount(2);

        var failed = leased[0].AsFailed(MessageFailure.FromError("handler failed", DateTimeOffset.UtcNow), DateTimeOffset.UtcNow.AddMinutes(1));
        var deadLettered = leased[1].AsDeadLettered(MessageFailure.FromError("poison", DateTimeOffset.UtcNow));

        var result = await store.PersistAsync([failed, deadLettered]).ConfigureAwait(false);

        result.AppliedCount.Should().Be(2);
        result.SkippedCount.Should().Be(0);

        var counts = await store.GetStatusCountsAsync().ConfigureAwait(false);
        counts[InboxStatus.Failed].Should().Be(1);
        counts[InboxStatus.DeadLettered].Should().Be(1);
    }

    /// <summary>
    ///     Verifies that requeueing handles empty lists, dead-lettered rows, and non-dead-lettered rows.
    /// </summary>
    /// <returns>A task that completes after requeue behavior is asserted.</returns>
    [Fact]
    public async Task RequeueAsync_WithEmptyAndMixedStatuses_ShouldRequeueOnlyDeadLettered()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        var empty = await store.RequeueAsync([]).ConfigureAwait(false);
        empty.Requested.Should().Be(0);
        empty.Requeued.Should().Be(0);

        await store.AddBatchAsync([CreateEnvelope(Guid.NewGuid()), CreateEnvelope(Guid.NewGuid())]).ConfigureAwait(false);
        var leased = await store.LeasePendingAsync(CreateLeaseRequest(batchSize: 2)).ConfigureAwait(false);
        await store.PersistAsync(
            [
                leased[0].AsDeadLettered(MessageFailure.FromError("poison", DateTimeOffset.UtcNow)),
                leased[1].AsFailed(MessageFailure.FromError("retry", DateTimeOffset.UtcNow))
            ]).ConfigureAwait(false);

        var pendingId = leased[1].Id;
        var deadId = leased[0].Id;

        var singlePending = await store.RequeueAsync([pendingId]).ConfigureAwait(false);
        singlePending.Requeued.Should().Be(0);

        var batch = await store.RequeueAsync([deadId, pendingId, Guid.NewGuid()]).ConfigureAwait(false);
        batch.Requested.Should().Be(3);
        batch.Requeued.Should().Be(1);

        var counts = await store.GetStatusCountsAsync().ConfigureAwait(false);
        counts[InboxStatus.Pending].Should().Be(1);
    }

    /// <summary>
    ///     Verifies that retention deletes only completed rows older than the cutoff.
    /// </summary>
    /// <returns>A task that completes after retention is asserted.</returns>
    [Fact]
    public async Task DeleteCompletedOlderThanAsync_WithOldAndRecent_ShouldDeleteOnlyOld()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        await store.AddBatchAsync([CreateEnvelope(Guid.NewGuid()), CreateEnvelope(Guid.NewGuid()), CreateEnvelope(Guid.NewGuid())]).ConfigureAwait(false);
        var leased = await store.LeasePendingAsync(CreateLeaseRequest(batchSize: 3)).ConfigureAwait(false);

        var oldCompleted = leased[0].AsCompleted(BaseTime.AddDays(-2));
        var recentCompleted = leased[1].AsCompleted(DateTimeOffset.UtcNow);
        var failed = leased[2].AsFailed(MessageFailure.FromError("retry", DateTimeOffset.UtcNow));

        await store.PersistAsync([oldCompleted, recentCompleted, failed]).ConfigureAwait(false);

        var deleted = await store.DeleteCompletedOlderThanAsync(BaseTime.AddDays(-1)).ConfigureAwait(false);
        deleted.Should().Be(1);

        var counts = await store.GetStatusCountsAsync().ConfigureAwait(false);
        counts[InboxStatus.Completed].Should().Be(1);
        counts[InboxStatus.Failed].Should().Be(1);
    }

    /// <summary>
    ///     Verifies that status counts and schema info report the inbox component and table.
    /// </summary>
    /// <returns>A task that completes after diagnostics stores are asserted.</returns>
    [Fact]
    public async Task DiagnosticsStores_ShouldReportCountsAndSchemaInfo()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        await store.AddAsync(CreateEnvelope(Guid.NewGuid())).ConfigureAwait(false);

        var counts = await store.GetStatusCountsAsync().ConfigureAwait(false);
        counts[InboxStatus.Pending].Should().Be(1);

        var schema = await store.GetSchemaInfoAsync().ConfigureAwait(false);
        schema.Component.Should().Be(SqliteSchemaComponents.Inbox);
        schema.ExpectedVersion.Should().Be(SqliteInboxSchema.CurrentSchemaVersion);
        schema.RecordedVersion.Should().Be(SqliteInboxSchema.CurrentSchemaVersion);
        schema.TableName.Should().Be("litebus_inbox_messages");
    }

    /// <summary>
    ///     Verifies that querying validates page size bounds and cursor format.
    /// </summary>
    /// <returns>A task that completes after query validation is asserted.</returns>
    [Fact]
    public async Task QueryAsync_WithInvalidPageSizeOrCursor_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        var zeroSize = async () => await store.QueryAsync(new InboxMessageFilter(), new InboxMessagePageRequest { PageSize = 0 }).ConfigureAwait(false);
        var tooLarge = async () => await store.QueryAsync(
            new InboxMessageFilter(),
            new InboxMessagePageRequest { PageSize = InboxMessagePageRequest.MaxPageSize + 1 }).ConfigureAwait(false);
        var badCursor = async () => await store.QueryAsync(
            new InboxMessageFilter(),
            new InboxMessagePageRequest { PageSize = 10, Cursor = "not-a-cursor" }).ConfigureAwait(false);

        await zeroSize.Should().ThrowAsync<ArgumentOutOfRangeException>().ConfigureAwait(false);
        await tooLarge.Should().ThrowAsync<ArgumentOutOfRangeException>().ConfigureAwait(false);
        await badCursor.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that querying pages through a cursor and filters by status and contract.
    /// </summary>
    /// <returns>A task that completes after paged queries are asserted.</returns>
    [Fact]
    public async Task QueryAsync_WithPagingAndFilters_ShouldReturnMatchingRows()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        await store.AddAsync(CreateEnvelope(firstId, contractName: "tests.commands.alpha")).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(secondId, contractName: "tests.commands.beta")).ConfigureAwait(false);

        var firstPage = await store.QueryAsync(
            new InboxMessageFilter(),
            new InboxMessagePageRequest { PageSize = 1 }).ConfigureAwait(false);

        firstPage.Items.Should().HaveCount(1);
        firstPage.HasMore.Should().BeTrue();
        firstPage.NextCursor.Should().NotBeNullOrWhiteSpace();

        var secondPage = await store.QueryAsync(
            new InboxMessageFilter(),
            new InboxMessagePageRequest { PageSize = 1, Cursor = firstPage.NextCursor }).ConfigureAwait(false);

        secondPage.Items.Should().HaveCount(1);
        secondPage.Items[0].Id.Should().NotBe(firstPage.Items[0].Id);

        var filtered = await store.QueryAsync(
            new InboxMessageFilter { ContractName = "tests.commands.beta" },
            new InboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);

        filtered.Items.Should().ContainSingle(item => item.Id == secondId);

        var byIds = await store.QueryAsync(
            new InboxMessageFilter { MessageIds = [firstId, Guid.NewGuid()] },
            new InboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);

        byIds.Items.Should().ContainSingle(item => item.Id == firstId);
    }

    /// <summary>
    ///     Verifies that purging deletes only rows that match the supplied filter.
    /// </summary>
    /// <returns>A task that completes after purge filtering is asserted.</returns>
    [Fact]
    public async Task PurgeAsync_WithStatusFilter_ShouldDeleteOnlyMatches()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        await store.AddBatchAsync([CreateEnvelope(Guid.NewGuid()), CreateEnvelope(Guid.NewGuid())]).ConfigureAwait(false);
        var leased = await store.LeasePendingAsync(CreateLeaseRequest(batchSize: 1)).ConfigureAwait(false);
        await store.PersistAsync([leased[0].AsCompleted(DateTimeOffset.UtcNow)]).ConfigureAwait(false);

        var deleted = await store.PurgeAsync(new InboxMessageFilter { Statuses = [InboxStatus.Completed] }).ConfigureAwait(false);
        deleted.Should().Be(1);

        var remaining = await store.GetStatusCountsAsync().ConfigureAwait(false);
        remaining.Values.Sum().Should().Be(1);
        remaining.Should().NotContainKey(InboxStatus.Completed);
    }

    /// <summary>
    ///     Verifies that binding a store to a null connection or transaction fails.
    /// </summary>
    /// <returns>A task that completes after the null guards are asserted.</returns>
    [Fact]
    public async Task UseExistingConnection_WithNullArguments_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);
        var lease = await factory.OpenConnectionAsync().ConfigureAwait(false);
        await using (lease.ConfigureAwait(false))
        {
            using var transaction = lease.Connection.BeginTransaction();

            var nullConnection = () => store.UseExistingConnection(null!, transaction);
            var nullTransaction = () => store.UseExistingConnection(lease.Connection, null!);

            nullConnection.Should().Throw<ArgumentNullException>();
            nullTransaction.Should().Throw<ArgumentNullException>();
        }
    }

    /// <summary>
    ///     Verifies that binding a store to a mismatched or closed connection fails.
    /// </summary>
    /// <returns>A task that completes after the invalid bindings are asserted.</returns>
    [Fact]
    public async Task UseExistingConnection_WithMismatchedOrClosed_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);
        var first = await factory.OpenConnectionAsync().ConfigureAwait(false);
        await using (first.ConfigureAwait(false))
        {
            var second = await factory.OpenConnectionAsync().ConfigureAwait(false);
            await using (second.ConfigureAwait(false))
            {
                using var transaction = second.Connection.BeginTransaction();

                var mismatched = () => store.UseExistingConnection(first.Connection, transaction);
                mismatched.Should().Throw<ArgumentException>();
            }
        }

        var closedFactory = _fixture.CreateConnectionFactory();
        await using var configuredClosedFactory = closedFactory.ConfigureAwait(false);
        var closedLease = await closedFactory.OpenConnectionAsync().ConfigureAwait(false);
        await using (closedLease.ConfigureAwait(false))
        {
            using var closedTransaction = closedLease.Connection.BeginTransaction();
            closedLease.Connection.Close();

            var closed = () => store.UseExistingConnection(closedLease.Connection, closedTransaction);
            closed.Should().Throw<ArgumentException>();
        }
    }

    /// <summary>
    ///     Verifies that a bound store commits inside the unit of work and rolls back on abort.
    /// </summary>
    /// <returns>A task that completes after commit and rollback are asserted.</returns>
    [Fact]
    public async Task UseExistingConnection_WithUnitOfWork_ShouldCommitAndRollback()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);

        var unitOfWork = new SqliteUnitOfWork(factory);
        await using var configuredUnitOfWork = unitOfWork.ConfigureAwait(false);
        await unitOfWork.BeginAsync().ConfigureAwait(false);
        unitOfWork.TryGetCurrent(out var connection, out var transaction).Should().BeTrue();
        var bound = store.UseExistingConnection(connection!, transaction!);
        await bound.AddAsync(CreateEnvelope(Guid.NewGuid())).ConfigureAwait(false);
        await unitOfWork.CommitAsync().ConfigureAwait(false);

        (await store.GetStatusCountsAsync().ConfigureAwait(false)).Values.Sum().Should().Be(1);

        var rollbackUnit = new SqliteUnitOfWork(factory);
        await using var configuredRollback = rollbackUnit.ConfigureAwait(false);
        await rollbackUnit.BeginAsync().ConfigureAwait(false);
        rollbackUnit.TryGetCurrent(out var rollbackConnection, out var rollbackTransaction).Should().BeTrue();
        var rollbackBound = store.UseExistingConnection(rollbackConnection!, rollbackTransaction!);
        await rollbackBound.AddAsync(CreateEnvelope(Guid.NewGuid())).ConfigureAwait(false);
        await rollbackUnit.RollbackAsync().ConfigureAwait(false);

        (await store.GetStatusCountsAsync().ConfigureAwait(false)).Values.Sum().Should().Be(1);
    }

    /// <summary>
    ///     Verifies that creating a transactional store through the registration joins the caller transaction.
    /// </summary>
    /// <returns>A task that completes after the bound store write is asserted.</returns>
    [Fact]
    public async Task Registration_CreateTransactionalStore_ShouldJoinCallerTransaction()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var registration = new SqliteInboxStoreRegistration(factory, new SqliteInboxStoreOptions());

        var lease = await factory.OpenConnectionAsync().ConfigureAwait(false);
        await using (lease.ConfigureAwait(false))
        {
            using var transaction = lease.Connection.BeginTransaction();
            var bound = registration.CreateTransactionalStore(lease.Connection, transaction);
            await bound.AddAsync(CreateEnvelope(Guid.NewGuid())).ConfigureAwait(false);
            transaction.Commit();
        }

        var store = new SqliteInboxStore(factory);
        (await store.GetStatusCountsAsync().ConfigureAwait(false)).Values.Sum().Should().Be(1);
    }

    /// <summary>
    ///     Verifies that the transactional participant rejects null registration and store arguments.
    /// </summary>
    /// <returns>A task that completes after the null guards are asserted.</returns>
    [Fact]
    public async Task Participant_Ctor_ShouldThrowWhenArgumentsAreNull()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var registration = new SqliteInboxStoreRegistration(factory, new SqliteInboxStoreOptions());
        var singleton = new SqliteInboxStore(factory);

        var nullRegistration = () => new SqliteTransactionalInboxParticipant(null!, singleton, null, SqliteTransactionalWriteMode.RequireActiveTransaction);
        var nullStore = () => new SqliteTransactionalInboxParticipant(registration, null!, null, SqliteTransactionalWriteMode.RequireActiveTransaction);

        nullRegistration.Should().Throw<ArgumentNullException>();
        nullStore.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the participant requires an active transaction in strict mode.
    /// </summary>
    /// <returns>A task that completes after the missing transaction is reported.</returns>
    [Fact]
    public async Task Participant_ResolveStore_WithoutAmbientTransaction_ShouldThrow()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var registration = new SqliteInboxStoreRegistration(factory, new SqliteInboxStoreOptions());
        var singleton = new SqliteInboxStore(factory);
        var participant = new SqliteTransactionalInboxParticipant(
            registration,
            singleton,
            new StubTransactionProvider(null, null),
            SqliteTransactionalWriteMode.RequireActiveTransaction);

        var act = () => participant.ResolveStore();

        act.Should().Throw<InvalidOperationException>().WithMessage("*active SQLite transaction*");
    }

    /// <summary>
    ///     Verifies that the participant falls back to the singleton store when immediate commit is allowed.
    /// </summary>
    /// <returns>A task that completes after the fallback is asserted.</returns>
    [Fact]
    public async Task Participant_ResolveStore_WithImmediateCommit_ShouldReturnSingleton()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var registration = new SqliteInboxStoreRegistration(factory, new SqliteInboxStoreOptions());
        var singleton = new SqliteInboxStore(factory);
        var participant = new SqliteTransactionalInboxParticipant(
            registration,
            singleton,
            new StubTransactionProvider(null, null),
            SqliteTransactionalWriteMode.AllowImmediateCommit);

        participant.ResolveStore().Should().BeSameAs(singleton);

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the participant returns a bound store when an ambient transaction is active.
    /// </summary>
    /// <returns>A task that completes after the bound store write is asserted.</returns>
    [Fact]
    public async Task Participant_ResolveStore_WithAmbientTransaction_ShouldReturnBoundStore()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var registration = new SqliteInboxStoreRegistration(factory, new SqliteInboxStoreOptions());
        var singleton = new SqliteInboxStore(factory);

        var lease = await factory.OpenConnectionAsync().ConfigureAwait(false);
        await using (lease.ConfigureAwait(false))
        {
            using var transaction = lease.Connection.BeginTransaction();
            var participant = new SqliteTransactionalInboxParticipant(
                registration,
                singleton,
                new StubTransactionProvider(lease.Connection, transaction),
                SqliteTransactionalWriteMode.RequireActiveTransaction);

            var bound = participant.ResolveStore();
            bound.Should().NotBeSameAs(singleton);
            await bound.AddAsync(CreateEnvelope(Guid.NewGuid())).ConfigureAwait(false);
            transaction.Commit();
        }

        (await singleton.GetStatusCountsAsync().ConfigureAwait(false)).Values.Sum().Should().Be(1);
    }

    /// <summary>
    ///     Verifies that the work signal wakes a waiting processor and reports committed notifications.
    /// </summary>
    /// <returns>A task that completes after the signal behavior is asserted.</returns>
    [Fact]
    public async Task WorkSignal_SignalAndCommitted_ShouldWakeWaiter()
    {
        using var workSignal = new SqliteInboxWorkSignal();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        var waiting = workSignal.WaitForWorkOrDelayAsync(TimeSpan.FromMinutes(1), cancellation.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(150), cancellation.Token).ConfigureAwait(false);
        workSignal.Signal();
        await waiting.ConfigureAwait(false);

        var committedWait = workSignal.WaitForWorkOrDelayAsync(TimeSpan.FromMinutes(1), cancellation.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(150), cancellation.Token).ConfigureAwait(false);
        await workSignal.OnCommittedAsync(cancellation.Token).ConfigureAwait(false);
        await committedWait.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that disposing the work signal releases its resources without failure.
    /// </summary>
    /// <returns>A task that completes after disposal is asserted.</returns>
    [Fact]
    public async Task WorkSignal_Dispose_ShouldReleaseWithoutFailure()
    {
        var disposable = new SqliteInboxWorkSignal();
        disposable.Dispose();

        var asyncDisposable = new SqliteInboxWorkSignal();
        await asyncDisposable.DisposeAsync().ConfigureAwait(false);

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the configuration exception carries the missing factory message.
    /// </summary>
    /// <returns>A task that completes after the message is asserted.</returns>
    [Fact]
    public async Task ConfigurationException_ShouldCarryMissingFactoryMessage()
    {
        var exception = new InboxSqliteStorageConfigurationException("A SQLite inbox connection factory must be configured.");

        exception.Message.Should().Contain("connection factory");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Creates a pending inbox envelope for one stored row.
    /// </summary>
    /// <param name="messageId">The message identifier.</param>
    /// <param name="createdAt">The creation timestamp.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="tenantId">The optional tenant identifier.</param>
    /// <param name="contractName">The contract name.</param>
    /// <param name="payload">The message payload.</param>
    /// <param name="visibleAfter">The optional visibility timestamp.</param>
    /// <returns>A pending inbox envelope.</returns>
    private static InboxEnvelope CreateEnvelope(
        Guid messageId,
        DateTimeOffset? createdAt = null,
        string? idempotencyKey = null,
        string? tenantId = null,
        string contractName = "tests.commands.sqlite.ship",
        string payload = """{"orderId":"1"}""",
        DateTimeOffset? visibleAfter = null)
    {
        return new InboxEnvelope
        {
            Id = messageId,
            ContractName = contractName,
            ContractVersion = 1,
            Payload = payload,
            CreatedAt = createdAt ?? BaseTime,
            AttemptCount = 0,
            Status = InboxStatus.Pending,
            IdempotencyKey = idempotencyKey ?? $"sqlite-inbox:{messageId:N}",
            TenantId = tenantId,
            VisibleAfter = visibleAfter
        };
    }

    /// <summary>
    ///     Creates a lease request for one inbox worker pass.
    /// </summary>
    /// <param name="batchSize">The maximum number of messages to lease.</param>
    /// <param name="leaseOwner">The lease owner identifier.</param>
    /// <param name="leaseDuration">The lease duration.</param>
    /// <param name="tenantId">The optional tenant filter.</param>
    /// <returns>A lease request.</returns>
    private static InboxLeaseRequest CreateLeaseRequest(
        int batchSize = 1,
        string leaseOwner = "edge-worker",
        TimeSpan? leaseDuration = null,
        string? tenantId = null)
    {
        return new InboxLeaseRequest
        {
            BatchSize = batchSize,
            LeaseOwner = leaseOwner,
            Now = DateTimeOffset.UtcNow,
            LeaseDuration = leaseDuration ?? TimeSpan.FromMinutes(5),
            TenantId = tenantId
        };
    }

    /// <summary>
    ///     Supplies a fixed ambient SQLite connection and transaction for participant resolution tests.
    /// </summary>
    private sealed class StubTransactionProvider : ISqliteTransactionProvider
    {
        /// <summary>
        ///     The stubbed connection returned when active.
        /// </summary>
        private readonly SqliteConnection? _connection;

        /// <summary>
        ///     The stubbed transaction returned when active.
        /// </summary>
        private readonly SqliteTransaction? _transaction;

        /// <summary>
        ///     Initializes a new instance of the <see cref="StubTransactionProvider" /> class.
        /// </summary>
        /// <param name="connection">The stubbed connection.</param>
        /// <param name="transaction">The stubbed transaction.</param>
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
}
