using LiteBus.Commands;
using LiteBus.Commands.Storage.Sqlite;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Commands;

/// <summary>
///     Covers the SQLite command storage builders, options, schema bootstrap, diagnostic probe, standalone
///     idempotency store, transactional idempotency store, unit of work, and composition overloads in
///     <c>LiteBus.Commands.Storage.Sqlite</c>, including null guards, validation failures, replay, fingerprint
///     mismatch, expiry takeover, rollback, and ambient transaction paths.
/// </summary>
public sealed class SqliteCommandsOptionsAndEdgeTests
{
    /// <summary>
    ///     Verifies that every <c>UseSqliteUnitOfWork</c> overload rejects a <see langword="null" /> builder.
    /// </summary>
    [Fact]
    public void UseSqliteUnitOfWork_WithNullBuilder_ShouldThrowArgumentNullException()
    {
        CommandModuleBuilder builder = null!;

        Action parameterless = () => builder.UseSqliteUnitOfWork();
        Action connectionString = () => builder.UseSqliteUnitOfWork("Data Source=unused.db");
        Action factory = () => builder.UseSqliteUnitOfWork((SqliteConnectionFactory) null!);
        Action configure = () => builder.UseSqliteUnitOfWork(static _ => { });

        parameterless.Should().Throw<ArgumentNullException>();
        connectionString.Should().Throw<ArgumentNullException>();
        factory.Should().Throw<ArgumentNullException>();
        configure.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that every <c>UseSqliteIdempotencyStore</c> overload rejects a <see langword="null" /> builder.
    /// </summary>
    [Fact]
    public void UseSqliteIdempotencyStore_WithNullBuilder_ShouldThrowArgumentNullException()
    {
        CommandModuleBuilder builder = null!;

        Action connectionString = () => builder.UseSqliteIdempotencyStore("Data Source=unused.db");
        Action configure = () => builder.UseSqliteIdempotencyStore(static _ => { });

        connectionString.Should().Throw<ArgumentNullException>();
        configure.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that the unit-of-work connection-string overload rejects missing connection strings.
    /// </summary>
    [Fact]
    public void UseSqliteUnitOfWork_WithNullOrWhiteSpaceConnectionString_ShouldThrowArgumentException()
    {
        string?[] connectionStrings = [null, string.Empty, "   "];

        foreach (var connectionString in connectionStrings)
        {
            Action act = () => new CommandModuleBuilder().UseSqliteUnitOfWork(connectionString!);

            act.Should().Throw<ArgumentException>();
        }
    }

    /// <summary>
    ///     Verifies that the unit-of-work factory overload rejects a <see langword="null" /> factory.
    /// </summary>
    [Fact]
    public void UseSqliteUnitOfWork_WithNullFactory_ShouldThrowArgumentNullException()
    {
        Action act = () => new CommandModuleBuilder().UseSqliteUnitOfWork((SqliteConnectionFactory) null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that the unit-of-work configure overload rejects a <see langword="null" /> action.
    /// </summary>
    [Fact]
    public void UseSqliteUnitOfWork_WithNullConfigure_ShouldThrowArgumentNullException()
    {
        Action act = () => new CommandModuleBuilder().UseSqliteUnitOfWork((Action<SqliteUnitOfWorkModuleBuilder>) null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that the idempotency connection-string overload rejects missing connection strings.
    /// </summary>
    [Fact]
    public void UseSqliteIdempotencyStore_WithNullOrWhiteSpaceConnectionString_ShouldThrowArgumentException()
    {
        string?[] connectionStrings = [null, string.Empty, "   "];

        foreach (var connectionString in connectionStrings)
        {
            Action act = () => new CommandModuleBuilder().UseSqliteIdempotencyStore(connectionString!);

            act.Should().Throw<ArgumentException>();
        }
    }

    /// <summary>
    ///     Verifies that the idempotency configure overload rejects a <see langword="null" /> action.
    /// </summary>
    [Fact]
    public void UseSqliteIdempotencyStore_WithNullConfigure_ShouldThrowArgumentNullException()
    {
        Action act = () => new CommandModuleBuilder().UseSqliteIdempotencyStore((Action<SqliteIdempotencyModuleBuilder>) null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that the builder extensions return the same builder for chaining.
    /// </summary>
    [Fact]
    public void BuilderExtensions_WithValidArguments_ShouldReturnSameBuilder()
    {
        var database = new SqliteTestDatabase();
        var factory = database.CreateFactory();

        try
        {
            var parameterlessBuilder = new CommandModuleBuilder();
            var factoryBuilder = new CommandModuleBuilder();
            var configureBuilder = new CommandModuleBuilder();
            var idempotencyBuilder = new CommandModuleBuilder();

            parameterlessBuilder.UseSqliteUnitOfWork().Should().BeSameAs(parameterlessBuilder);
            factoryBuilder.UseSqliteUnitOfWork(factory).Should().BeSameAs(factoryBuilder);
            configureBuilder.UseSqliteUnitOfWork(static _ => { }).Should().BeSameAs(configureBuilder);
            idempotencyBuilder.UseSqliteIdempotencyStore(static _ => { }).Should().BeSameAs(idempotencyBuilder);
        }
        finally
        {
            factory.Dispose();
            database.Dispose();
        }
    }

    /// <summary>
    ///     Verifies that the idempotency module builder rejects <see langword="null" /> connection inputs and options.
    /// </summary>
    [Fact]
    public void IdempotencyModuleBuilder_WithNullArguments_ShouldThrow()
    {
        string?[] connectionStrings = [null, string.Empty, "   "];

        foreach (var connectionString in connectionStrings)
        {
            Action act = () => new SqliteIdempotencyModuleBuilder().UseConnectionString(connectionString!);

            act.Should().Throw<ArgumentException>();
        }

        Action factory = () => new SqliteIdempotencyModuleBuilder().UseConnectionFactory(null!);
        Action options = () => new SqliteIdempotencyModuleBuilder().UseConnectionOptions(null!);
        Action existing = () => new SqliteIdempotencyModuleBuilder().UseExistingConnection(null!);
        Action storeOptions = () => new SqliteIdempotencyModuleBuilder().UseOptions(null!);

        factory.Should().Throw<ArgumentNullException>();
        options.Should().Throw<ArgumentNullException>();
        existing.Should().Throw<ArgumentNullException>();
        storeOptions.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that the idempotency module builder methods return the same builder for chaining.
    /// </summary>
    [Fact]
    public void IdempotencyModuleBuilder_WithValidArguments_ShouldReturnSameBuilder()
    {
        var builder = new SqliteIdempotencyModuleBuilder();

        builder.UseConnectionString("Data Source=SqliteCommandsOptionsAndEdgeTests.db").Should().BeSameAs(builder);
        builder.UseOptions(new SqliteIdempotencyStoreOptions()).Should().BeSameAs(builder);
        builder.DisableSchemaInitialization().Should().BeSameAs(builder);
        builder.EnableAmbientTransactionProvider().Should().BeSameAs(builder);
        builder.EnableAmbientTransactionProvider(SqliteTransactionalWriteMode.AllowImmediateCommit).Should().BeSameAs(builder);
    }

    /// <summary>
    ///     Verifies that the unit-of-work module builder rejects <see langword="null" /> connection inputs.
    /// </summary>
    [Fact]
    public void UnitOfWorkModuleBuilder_WithNullArguments_ShouldThrow()
    {
        string?[] connectionStrings = [null, string.Empty, "   "];

        foreach (var connectionString in connectionStrings)
        {
            Action act = () => new SqliteUnitOfWorkModuleBuilder().UseConnectionString(connectionString!);

            act.Should().Throw<ArgumentException>();
        }

        Action factory = () => new SqliteUnitOfWorkModuleBuilder().UseConnectionFactory(null!);
        Action options = () => new SqliteUnitOfWorkModuleBuilder().UseConnectionOptions(null!);
        Action existing = () => new SqliteUnitOfWorkModuleBuilder().UseExistingConnection(null!);

        factory.Should().Throw<ArgumentNullException>();
        options.Should().Throw<ArgumentNullException>();
        existing.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that the unit-of-work module builder methods return the same builder for chaining.
    /// </summary>
    [Fact]
    public void UnitOfWorkModuleBuilder_WithValidArguments_ShouldReturnSameBuilder()
    {
        var database = new SqliteTestDatabase();
        var factory = database.CreateFactory();

        try
        {
            var builder = new SqliteUnitOfWorkModuleBuilder();

            builder.UseConnectionFactory(factory).Should().BeSameAs(builder);
            builder.UseConnectionString("Data Source=SqliteCommandsOptionsAndEdgeTests.db").Should().BeSameAs(builder);
            builder.UseConnectionOptions(new SqliteConnectionOptions { ConnectionString = database.ConnectionString }).Should().BeSameAs(builder);
        }
        finally
        {
            factory.Dispose();
            database.Dispose();
        }
    }

    /// <summary>
    ///     Verifies that the idempotency module rejects a <see langword="null" /> builder action.
    /// </summary>
    [Fact]
    public void SqliteIdempotencyModule_WithNullBuilder_ShouldThrowArgumentNullException()
    {
        Action act = () => _ = new SqliteIdempotencyModule(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that the idempotency module rejects a <see langword="null" /> module configuration.
    /// </summary>
    [Fact]
    public void SqliteIdempotencyModule_WithNullConfiguration_ShouldThrowArgumentNullException()
    {
        var module = new SqliteIdempotencyModule(static _ => { });

        Action act = () => module.Build(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that the idempotency store registration captures its factory and options.
    /// </summary>
    [Fact]
    public void SqliteIdempotencyStoreRegistration_WithValidArguments_ShouldCaptureFactoryAndOptions()
    {
        var database = new SqliteTestDatabase();
        var factory = database.CreateFactory();

        try
        {
            var options = new SqliteIdempotencyStoreOptions();
            var registration = new SqliteIdempotencyStoreRegistration(factory, options);

            registration.ConnectionFactory.Should().BeSameAs(factory);
            registration.Options.Should().BeSameAs(options);

            Action nullFactory = () => _ = new SqliteIdempotencyStoreRegistration(null!, options);
            Action nullOptions = () => _ = new SqliteIdempotencyStoreRegistration(factory, null!);

            nullFactory.Should().Throw<ArgumentNullException>();
            nullOptions.Should().Throw<ArgumentNullException>();
        }
        finally
        {
            factory.Dispose();
            database.Dispose();
        }
    }

    /// <summary>
    ///     Verifies that the schema initializer rejects a <see langword="null" /> registration.
    /// </summary>
    [Fact]
    public void SqliteIdempotencySchemaInitializer_WithNullRegistration_ShouldThrowArgumentNullException()
    {
        Action act = () => _ = new SqliteIdempotencySchemaInitializer(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that the schema diagnostic check rejects a <see langword="null" /> registration.
    /// </summary>
    [Fact]
    public void SqliteIdempotencySchemaDiagnosticCheck_WithNullRegistration_ShouldThrowArgumentNullException()
    {
        Action act = () => _ = new SqliteIdempotencySchemaDiagnosticCheck(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that the idempotency store options carry the documented defaults.
    /// </summary>
    [Fact]
    public void StoreOptions_Defaults_ShouldMatchDocumentedValues()
    {
        var options = new SqliteIdempotencyStoreOptions();

        options.TableName.Should().Be("litebus_idempotency_keys");
        options.ClaimTimeout.Should().Be(TimeSpan.FromMinutes(5));
        options.EnsureSchemaCreationOnStartup.Should().BeTrue();
        options.ValidateSchemaCreationOnStartup.Should().BeFalse();
        options.ValidateIndexesOnStartup.Should().BeTrue();
        options.MetadataTableName.Should().Be("litebus_schema_versions");

        Action validate = () => options.Validate();

        validate.Should().NotThrow();
    }

    /// <summary>
    ///     Verifies that option validation rejects zero and negative claim timeouts.
    /// </summary>
    [Fact]
    public void StoreOptions_ValidateNonPositiveTimeout_ShouldThrowArgumentOutOfRangeException()
    {
        var zero = new SqliteIdempotencyStoreOptions { ClaimTimeout = TimeSpan.Zero };
        var negative = new SqliteIdempotencyStoreOptions { ClaimTimeout = TimeSpan.FromMinutes(-1) };

        Action zeroAct = () => zero.Validate();
        Action negativeAct = () => negative.Validate();

        zeroAct.Should().Throw<ArgumentOutOfRangeException>();
        negativeAct.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    ///     Verifies that the standalone store rejects a <see langword="null" /> connection factory.
    /// </summary>
    [Fact]
    public void SqliteIdempotencyStore_WithNullFactory_ShouldThrowArgumentNullException()
    {
        Action act = () => _ = new SqliteIdempotencyStore(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that the standalone store validates its claim timeout at construction.
    /// </summary>
    [Fact]
    public void SqliteIdempotencyStore_WithNonPositiveTimeout_ShouldThrowArgumentOutOfRangeException()
    {
        var database = new SqliteTestDatabase();
        var factory = database.CreateFactory();

        try
        {
            Action zero = () => _ = new SqliteIdempotencyStore(factory, new SqliteIdempotencyStoreOptions { ClaimTimeout = TimeSpan.Zero });
            Action negative = () => _ = new SqliteIdempotencyStore(factory, new SqliteIdempotencyStoreOptions { ClaimTimeout = TimeSpan.FromMinutes(-1) });

            zero.Should().Throw<ArgumentOutOfRangeException>();
            negative.Should().Throw<ArgumentOutOfRangeException>();
        }
        finally
        {
            factory.Dispose();
            database.Dispose();
        }
    }

    /// <summary>
    ///     Verifies that the transactional store validates its claim timeout at construction.
    /// </summary>
    [Fact]
    public void TransactionalStore_WithNonPositiveTimeout_ShouldThrowArgumentOutOfRangeException()
    {
        var database = new SqliteTestDatabase();
        var factory = database.CreateFactory();

        try
        {
            Action zero = () => _ = new SqliteTransactionalIdempotencyStore(
                factory,
                null,
                new SqliteIdempotencyStoreOptions { ClaimTimeout = TimeSpan.Zero },
                SqliteTransactionalWriteMode.AllowImmediateCommit);
            Action negative = () => _ = new SqliteTransactionalIdempotencyStore(
                factory,
                null,
                new SqliteIdempotencyStoreOptions { ClaimTimeout = TimeSpan.FromMinutes(-1) },
                SqliteTransactionalWriteMode.AllowImmediateCommit);

            zero.Should().Throw<ArgumentOutOfRangeException>();
            negative.Should().Throw<ArgumentOutOfRangeException>();
        }
        finally
        {
            factory.Dispose();
            database.Dispose();
        }
    }

    /// <summary>
    ///     Verifies that immediate-commit mode requires a connection factory.
    /// </summary>
    [Fact]
    public void TransactionalStore_AllowImmediateCommitWithoutFactory_ShouldThrowArgumentNullException()
    {
        Action act = () => _ = new SqliteTransactionalIdempotencyStore(
            null,
            null,
            null,
            SqliteTransactionalWriteMode.AllowImmediateCommit);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that the standalone store rejects missing keys and claim tokens.
    /// </summary>
    /// <returns>A task that completes after the guard assertions succeed.</returns>
    [Fact]
    public async Task Store_KeyAndTokenGuards_ShouldThrowArgumentException()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var store = new SqliteIdempotencyStore(factory);
                string?[] invalidValues = [null, string.Empty, "   "];

                foreach (var value in invalidValues)
                {
                    Func<Task> claim = () => store.TryClaimAsync(value!, null, CancellationToken.None);
                    Func<Task> completeKey = () => store.CompleteAsync(value!, "token", null, CancellationToken.None);
                    Func<Task> completeToken = () => store.CompleteAsync("key", value!, null, CancellationToken.None);
                    Func<Task> releaseKey = () => store.ReleaseAsync(value!, "token", CancellationToken.None);
                    Func<Task> releaseToken = () => store.ReleaseAsync("key", value!, CancellationToken.None);

                    await claim.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                    await completeKey.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                    await completeToken.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                    await releaseKey.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                    await releaseToken.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that the transactional store rejects missing keys and claim tokens before touching storage.
    /// </summary>
    /// <returns>A task that completes after the guard assertions succeed.</returns>
    [Fact]
    public async Task TransactionalStore_KeyAndTokenGuards_ShouldThrowArgumentException()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var store = new SqliteTransactionalIdempotencyStore(
                    factory,
                    null,
                    null,
                    SqliteTransactionalWriteMode.AllowImmediateCommit);
                string?[] invalidValues = [null, string.Empty, "   "];

                foreach (var value in invalidValues)
                {
                    Func<Task> claim = () => store.TryClaimAsync(value!, null, CancellationToken.None);
                    Func<Task> completeKey = () => store.CompleteAsync(value!, "token", null, CancellationToken.None);
                    Func<Task> completeToken = () => store.CompleteAsync("key", value!, null, CancellationToken.None);
                    Func<Task> releaseKey = () => store.ReleaseAsync(value!, "token", CancellationToken.None);
                    Func<Task> releaseToken = () => store.ReleaseAsync("key", value!, CancellationToken.None);

                    await claim.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                    await completeKey.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                    await completeToken.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                    await releaseKey.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                    await releaseToken.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies the schema version, component name, and SQL file inventory of the idempotency schema.
    /// </summary>
    [Fact]
    public void Schema_Constants_ShouldIdentifyVersionOneIdempotencyComponent()
    {
        SqliteIdempotencySchema.CurrentSchemaVersion.Should().Be(1);
        SqliteIdempotencySchema.ComponentName.Should().Be(SqliteSchemaComponents.Idempotency);
        SqliteIdempotencySchema.ComponentName.Should().Be("idempotency");
        SqliteIdempotencySchema.SqlFiles.Should().HaveCount(2);
    }

    /// <summary>
    ///     Verifies that the canonical SQL paths point below the package SQL folder and stay distinct.
    /// </summary>
    [Fact]
    public void SchemaSqlPaths_Constants_ShouldPointUnderPackageSqlFolder()
    {
        SqliteIdempotencySchemaSqlPaths.V1Create.Should().StartWith("src/LiteBus.Commands.Storage.Sqlite/Sql/");
        SqliteIdempotencySchemaSqlPaths.V1EnsureIndexes.Should().StartWith("src/LiteBus.Commands.Storage.Sqlite/Sql/");
        SqliteIdempotencySchemaSqlPaths.V1Create.Should().EndWith(".sql");
        SqliteIdempotencySchemaSqlPaths.V1EnsureIndexes.Should().EndWith(".sql");
        SqliteIdempotencySchemaSqlPaths.V1Create.Should().NotBe(SqliteIdempotencySchemaSqlPaths.V1EnsureIndexes);
    }

    /// <summary>
    ///     Verifies that the rendered create script uses the default table name and honors a custom one.
    /// </summary>
    [Fact]
    public void Schema_GetCreateScript_ShouldRenderDefaultAndCustomTableNames()
    {
        var script = SqliteIdempotencySchema.GetCreateScript();

        script.Should().Contain("litebus_idempotency_keys");

        var custom = new SqliteIdempotencyStoreOptions { TableName = "custom_idempotency_keys" };
        var customScript = SqliteIdempotencySchema.GetCreateScript(custom);

        customScript.Should().Contain("custom_idempotency_keys");
        customScript.Should().NotContain("litebus_idempotency_keys");
    }

    /// <summary>
    ///     Verifies that schema creation is idempotent and validation passes afterwards.
    /// </summary>
    /// <returns>A task that completes after the round trip succeeds.</returns>
    [Fact]
    public async Task Schema_EnsureAndValidate_ShouldRoundTripAndTolerateRepeatEnsure()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);
                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);
                await SqliteIdempotencySchema.ValidateAsync(factory, options).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that schema bootstrap rejects a <see langword="null" /> connection factory.
    /// </summary>
    /// <returns>A task that completes after the guard assertions succeed.</returns>
    [Fact]
    public async Task Schema_NullFactoryGuards_ShouldThrowArgumentNullException()
    {
        Func<Task> ensure = () => SqliteIdempotencySchema.EnsureAsync(null!);
        Func<Task> validate = () => SqliteIdempotencySchema.ValidateAsync(null!);

        await ensure.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        await validate.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validation reports drift when the idempotency table is missing.
    /// </summary>
    /// <returns>A task that completes after the drift details are asserted.</returns>
    [Fact]
    public async Task Schema_ValidateMissingTable_ShouldThrowDriftException()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                Func<Task> act = () => SqliteIdempotencySchema.ValidateAsync(factory, options);

                var outcome = await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);

                outcome.Which.Component.Should().Be(SqliteIdempotencySchema.ComponentName);
                outcome.Which.TableName.Should().Be(options.TableName);
                outcome.Which.ExpectedVersion.Should().Be(SqliteIdempotencySchema.CurrentSchemaVersion);
            }
        }
    }

    /// <summary>
    ///     Verifies that validation reports drift when a different table name was created.
    /// </summary>
    /// <returns>A task that completes after the drift is asserted.</returns>
    [Fact]
    public async Task Schema_ValidateUnexpectedTableName_ShouldThrowDriftException()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var created = new SqliteIdempotencyStoreOptions { TableName = "created_idempotency_keys" };
                var validated = new SqliteIdempotencyStoreOptions { TableName = "other_idempotency_keys" };

                await SqliteIdempotencySchema.EnsureAsync(factory, created).ConfigureAwait(false);

                Func<Task> act = () => SqliteIdempotencySchema.ValidateAsync(factory, validated);

                await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the startup task creates the schema when schema creation is enabled.
    /// </summary>
    /// <returns>A task that completes after validation passes on the created schema.</returns>
    [Fact]
    public async Task SchemaInitializer_EnsureEnabled_ShouldCreateSchema()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions { EnsureSchemaCreationOnStartup = true };
                var initializer = new SqliteIdempotencySchemaInitializer(new SqliteIdempotencyStoreRegistration(factory, options));

                await initializer.RunAsync(CancellationToken.None).ConfigureAwait(false);
                await SqliteIdempotencySchema.ValidateAsync(factory, options).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the startup task leaves the schema missing when bootstrap is disabled.
    /// </summary>
    /// <returns>A task that completes after the missing schema is asserted.</returns>
    [Fact]
    public async Task SchemaInitializer_EnsureDisabled_ShouldLeaveSchemaMissing()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions
                {
                    EnsureSchemaCreationOnStartup = false,
                    ValidateSchemaCreationOnStartup = false
                };
                var initializer = new SqliteIdempotencySchemaInitializer(new SqliteIdempotencyStoreRegistration(factory, options));

                await initializer.RunAsync(CancellationToken.None).ConfigureAwait(false);

                Func<Task> act = () => SqliteIdempotencySchema.ValidateAsync(factory, options);

                await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the startup task validates the schema when validation is enabled without creation.
    /// </summary>
    /// <returns>A task that completes after the drift is asserted.</returns>
    [Fact]
    public async Task SchemaInitializer_ValidateEnabledWithoutSchema_ShouldThrowDriftException()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions
                {
                    EnsureSchemaCreationOnStartup = false,
                    ValidateSchemaCreationOnStartup = true
                };
                var initializer = new SqliteIdempotencySchemaInitializer(new SqliteIdempotencyStoreRegistration(factory, options));

                Func<Task> act = () => initializer.RunAsync(CancellationToken.None);

                await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the diagnostic check reports its stable probe name.
    /// </summary>
    [Fact]
    public void DiagnosticCheck_Name_ShouldMatchCheckNameConstant()
    {
        var database = new SqliteTestDatabase();
        var factory = database.CreateFactory();

        try
        {
            var check = new SqliteIdempotencySchemaDiagnosticCheck(
                new SqliteIdempotencyStoreRegistration(factory, new SqliteIdempotencyStoreOptions()));

            SqliteIdempotencySchemaDiagnosticCheck.CheckName.Should().Be("commands.idempotency.sqlite.schema");
            check.Name.Should().Be(SqliteIdempotencySchemaDiagnosticCheck.CheckName);
        }
        finally
        {
            factory.Dispose();
            database.Dispose();
        }
    }

    /// <summary>
    ///     Verifies that the diagnostic check reports healthy with details when the schema is current.
    /// </summary>
    /// <returns>A task that completes after the healthy probe result is asserted.</returns>
    [Fact]
    public async Task DiagnosticCheck_HealthySchema_ShouldReportHealthyWithDetails()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var check = new SqliteIdempotencySchemaDiagnosticCheck(new SqliteIdempotencyStoreRegistration(factory, options));
                var result = await check.CheckAsync().ConfigureAwait(false);

                result.Status.Should().Be(DiagnosticStatus.Healthy);
                result.Description.Should().NotBeNullOrWhiteSpace();
                result.Data.Should().NotBeNull();
                result.Data!["component"].Should().Be(SqliteIdempotencySchema.ComponentName);
                result.Data!["expectedVersion"].Should().Be(SqliteIdempotencySchema.CurrentSchemaVersion);
                result.Data!["tableName"].Should().Be(options.TableName);
            }
        }
    }

    /// <summary>
    ///     Verifies that the diagnostic check reports unhealthy with versions when the schema is missing.
    /// </summary>
    /// <returns>A task that completes after the unhealthy probe result is asserted.</returns>
    [Fact]
    public async Task DiagnosticCheck_MissingSchema_ShouldReportUnhealthyWithVersions()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();
                var check = new SqliteIdempotencySchemaDiagnosticCheck(new SqliteIdempotencyStoreRegistration(factory, options));

                var result = await check.CheckAsync().ConfigureAwait(false);

                result.Status.Should().Be(DiagnosticStatus.Unhealthy);
                result.Description.Should().NotBeNullOrWhiteSpace();
                result.Data.Should().NotBeNull();
                result.Data!["component"].Should().Be(SqliteIdempotencySchema.ComponentName);
                result.Data!["expectedVersion"].Should().Be(SqliteIdempotencySchema.CurrentSchemaVersion);
                result.Data!["actualVersion"].Should().Be(0);
                result.Data!["tableName"].Should().Be(options.TableName);
            }
        }
    }

    /// <summary>
    ///     Verifies that the first claim on a key is granted with a unique token.
    /// </summary>
    /// <returns>A task that completes after the granted claim is asserted.</returns>
    [Fact]
    public async Task Store_FirstClaim_ShouldGrantUniqueToken()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var store = new SqliteIdempotencyStore(factory, options);
                var first = await store.TryClaimAsync("first-claim", "fingerprint", CancellationToken.None).ConfigureAwait(false);
                var second = await store.TryClaimAsync("other-key", null, CancellationToken.None).ConfigureAwait(false);

                first.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
                first.ClaimToken.Should().NotBeNullOrWhiteSpace();
                second.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
                second.ClaimToken.Should().NotBeNullOrWhiteSpace();
                second.ClaimToken.Should().NotBe(first.ClaimToken);
            }
        }
    }

    /// <summary>
    ///     Verifies that a second claim on an unsettled key reports in flight regardless of fingerprint.
    /// </summary>
    /// <returns>A task that completes after both refusals are asserted.</returns>
    [Fact]
    public async Task Store_SecondClaimBeforeExpiry_ShouldReportInFlight()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var store = new SqliteIdempotencyStore(factory, options);
                var granted = await store.TryClaimAsync("in-flight-key", "original", CancellationToken.None).ConfigureAwait(false);
                var sameFingerprint = await store.TryClaimAsync("in-flight-key", "original", CancellationToken.None).ConfigureAwait(false);
                var otherFingerprint = await store.TryClaimAsync("in-flight-key", "different", CancellationToken.None).ConfigureAwait(false);
                var missingFingerprint = await store.TryClaimAsync("in-flight-key", null, CancellationToken.None).ConfigureAwait(false);

                granted.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
                sameFingerprint.Outcome.Should().Be(IdempotencyClaimOutcome.InFlight);
                otherFingerprint.Outcome.Should().Be(IdempotencyClaimOutcome.InFlight);
                missingFingerprint.Outcome.Should().Be(IdempotencyClaimOutcome.InFlight);
            }
        }
    }

    /// <summary>
    ///     Verifies that a completed claim replays its payload on repeat claims.
    /// </summary>
    /// <returns>A task that completes after the replay is asserted.</returns>
    [Fact]
    public async Task Store_CompleteThenClaim_ShouldReplayPayload()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var store = new SqliteIdempotencyStore(factory, options);
                var granted = await store.TryClaimAsync("replay-key", "fingerprint", CancellationToken.None).ConfigureAwait(false);

                await store.CompleteAsync("replay-key", granted.ClaimToken!, "replay-payload", CancellationToken.None).ConfigureAwait(false);

                var replay = await store.TryClaimAsync("replay-key", "fingerprint", CancellationToken.None).ConfigureAwait(false);
                var replayWithoutFingerprint = await store.TryClaimAsync("replay-key", null, CancellationToken.None).ConfigureAwait(false);

                replay.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
                replay.Payload.Should().Be("replay-payload");
                replay.ClaimToken.Should().BeNull();
                replayWithoutFingerprint.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
                replayWithoutFingerprint.Payload.Should().Be("replay-payload");
            }
        }
    }

    /// <summary>
    ///     Verifies that fingerprint mismatch is reported only when both stored and incoming fingerprints are set and differ.
    /// </summary>
    /// <returns>A task that completes after all fingerprint combinations are asserted.</returns>
    [Fact]
    public async Task Store_CompletedKeyFingerprints_ShouldMismatchOnlyWhenBothSet()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var store = new SqliteIdempotencyStore(factory, options);
                var withFingerprint = await store.TryClaimAsync("fingerprinted-key", "stored", CancellationToken.None).ConfigureAwait(false);

                await store.CompleteAsync("fingerprinted-key", withFingerprint.ClaimToken!, "payload", CancellationToken.None).ConfigureAwait(false);

                var mismatch = await store.TryClaimAsync("fingerprinted-key", "other", CancellationToken.None).ConfigureAwait(false);

                mismatch.Outcome.Should().Be(IdempotencyClaimOutcome.FingerprintMismatch);

                var withoutFingerprint = await store.TryClaimAsync("unfingerprinted-key", null, CancellationToken.None).ConfigureAwait(false);

                await store.CompleteAsync("unfingerprinted-key", withoutFingerprint.ClaimToken!, "payload", CancellationToken.None).ConfigureAwait(false);

                var replayWithFingerprint = await store.TryClaimAsync("unfingerprinted-key", "anything", CancellationToken.None).ConfigureAwait(false);

                replayWithFingerprint.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
                replayWithFingerprint.Payload.Should().Be("payload");
            }
        }
    }

    /// <summary>
    ///     Verifies that completing with a stale token leaves the active claim unsettled.
    /// </summary>
    /// <returns>A task that completes after the fenced completion is asserted.</returns>
    [Fact]
    public async Task Store_CompleteWithWrongToken_ShouldLeaveClaimUnsettled()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var store = new SqliteIdempotencyStore(factory, options);
                var granted = await store.TryClaimAsync("fenced-complete-key", null, CancellationToken.None).ConfigureAwait(false);

                await store.CompleteAsync("fenced-complete-key", "stale-token", "stale-payload", CancellationToken.None).ConfigureAwait(false);

                var stillInFlight = await store.TryClaimAsync("fenced-complete-key", null, CancellationToken.None).ConfigureAwait(false);

                stillInFlight.Outcome.Should().Be(IdempotencyClaimOutcome.InFlight);

                await store.CompleteAsync("fenced-complete-key", granted.ClaimToken!, "fresh-payload", CancellationToken.None).ConfigureAwait(false);

                var replay = await store.TryClaimAsync("fenced-complete-key", null, CancellationToken.None).ConfigureAwait(false);

                replay.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
                replay.Payload.Should().Be("fresh-payload");
            }
        }
    }

    /// <summary>
    ///     Verifies that releasing with a stale token keeps the active claim.
    /// </summary>
    /// <returns>A task that completes after the fenced release is asserted.</returns>
    [Fact]
    public async Task Store_ReleaseWithWrongToken_ShouldKeepClaim()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var store = new SqliteIdempotencyStore(factory, options);
                var granted = await store.TryClaimAsync("fenced-release-key", null, CancellationToken.None).ConfigureAwait(false);

                await store.ReleaseAsync("fenced-release-key", "stale-token", CancellationToken.None).ConfigureAwait(false);

                var stillInFlight = await store.TryClaimAsync("fenced-release-key", null, CancellationToken.None).ConfigureAwait(false);

                stillInFlight.Outcome.Should().Be(IdempotencyClaimOutcome.InFlight);

                await store.ReleaseAsync("fenced-release-key", granted.ClaimToken!, CancellationToken.None).ConfigureAwait(false);

                var reclaimed = await store.TryClaimAsync("fenced-release-key", null, CancellationToken.None).ConfigureAwait(false);

                reclaimed.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
                reclaimed.ClaimToken.Should().NotBe(granted.ClaimToken);
            }
        }
    }

    /// <summary>
    ///     Verifies that releasing with the granted token removes the claim so the key can be claimed again.
    /// </summary>
    /// <returns>A task that completes after the reclaim is asserted.</returns>
    [Fact]
    public async Task Store_ReleaseWithCorrectToken_ShouldAllowReclaimWithNewToken()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var store = new SqliteIdempotencyStore(factory, options);
                var granted = await store.TryClaimAsync("released-key", "fingerprint", CancellationToken.None).ConfigureAwait(false);

                await store.ReleaseAsync("released-key", granted.ClaimToken!, CancellationToken.None).ConfigureAwait(false);

                (await CountAsync(database, $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)};").ConfigureAwait(false)).Should().Be(0);

                var reclaimed = await store.TryClaimAsync("released-key", "fingerprint", CancellationToken.None).ConfigureAwait(false);

                reclaimed.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
                reclaimed.ClaimToken.Should().NotBe(granted.ClaimToken);
            }
        }
    }

    /// <summary>
    ///     Verifies that completing or releasing a missing key succeeds without recording anything.
    /// </summary>
    /// <returns>A task that completes after the missing-key operations are asserted.</returns>
    [Fact]
    public async Task Store_MissingKeyCompleteAndRelease_ShouldSucceedWithoutRecording()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var store = new SqliteIdempotencyStore(factory, options);

                await store.CompleteAsync("missing-complete-key", "missing-token", "payload", CancellationToken.None).ConfigureAwait(false);
                await store.ReleaseAsync("missing-release-key", "missing-token", CancellationToken.None).ConfigureAwait(false);

                (await CountAsync(database, $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)};").ConfigureAwait(false)).Should().Be(0);

                var claim = await store.TryClaimAsync("missing-complete-key", null, CancellationToken.None).ConfigureAwait(false);

                claim.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
            }
        }
    }

    /// <summary>
    ///     Verifies that releasing a completed row keeps the recorded payload for replays.
    /// </summary>
    /// <returns>A task that completes after the completed row survives the release.</returns>
    [Fact]
    public async Task Store_ReleaseAfterComplete_ShouldKeepCompletedPayload()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var store = new SqliteIdempotencyStore(factory, options);
                var granted = await store.TryClaimAsync("completed-release-key", null, CancellationToken.None).ConfigureAwait(false);

                await store.CompleteAsync("completed-release-key", granted.ClaimToken!, "kept-payload", CancellationToken.None).ConfigureAwait(false);
                await store.ReleaseAsync("completed-release-key", granted.ClaimToken!, CancellationToken.None).ConfigureAwait(false);

                var replay = await store.TryClaimAsync("completed-release-key", null, CancellationToken.None).ConfigureAwait(false);

                replay.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
                replay.Payload.Should().Be("kept-payload");
            }
        }
    }

    /// <summary>
    ///     Verifies that an expired claim is taken over with a new token and the stale token is fenced.
    /// </summary>
    /// <returns>A task that completes after the takeover and fenced settlement are asserted.</returns>
    [Fact]
    public async Task Store_ExpiredClaim_ShouldGrantTakeoverAndFenceStaleToken()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var store = new SqliteIdempotencyStore(factory, options);
                var abandoned = await store.TryClaimAsync("expiring-key", "old-fingerprint", CancellationToken.None).ConfigureAwait(false);

                abandoned.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);

                await ExpireClaimAsync(factory, SqliteIdentifier.Quote(options.TableName), "expiring-key", options.ClaimTimeout).ConfigureAwait(false);

                var takeover = await store.TryClaimAsync("expiring-key", "new-fingerprint", CancellationToken.None).ConfigureAwait(false);

                takeover.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
                takeover.ClaimToken.Should().NotBe(abandoned.ClaimToken);

                await store.CompleteAsync("expiring-key", abandoned.ClaimToken!, "stale-payload", CancellationToken.None).ConfigureAwait(false);
                await store.CompleteAsync("expiring-key", takeover.ClaimToken!, "fresh-payload", CancellationToken.None).ConfigureAwait(false);

                var replay = await store.TryClaimAsync("expiring-key", "new-fingerprint", CancellationToken.None).ConfigureAwait(false);
                var staleFingerprint = await store.TryClaimAsync("expiring-key", "old-fingerprint", CancellationToken.None).ConfigureAwait(false);

                replay.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
                replay.Payload.Should().Be("fresh-payload");
                staleFingerprint.Outcome.Should().Be(IdempotencyClaimOutcome.FingerprintMismatch);
            }
        }
    }

    /// <summary>
    ///     Verifies that cancelled operations on the standalone store observe cancellation.
    /// </summary>
    /// <returns>A task that completes after cancellation is asserted on every method.</returns>
    [Fact]
    public async Task Store_CanceledToken_ShouldThrowOperationCanceledException()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var store = new SqliteIdempotencyStore(factory, options);
                var canceled = new CancellationToken(canceled: true);

                Func<Task> claim = () => store.TryClaimAsync("canceled-key", null, canceled);
                Func<Task> complete = () => store.CompleteAsync("canceled-key", "token", null, canceled);
                Func<Task> release = () => store.ReleaseAsync("canceled-key", "token", canceled);

                await claim.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
                await complete.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
                await release.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the store works when the in-process write gate is disabled.
    /// </summary>
    /// <returns>A task that completes after the claim and completion succeed without gating.</returns>
    [Fact]
    public async Task Store_WithWriteGateDisabled_ShouldClaimAndComplete()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var pragmas = new SqlitePragmaOptions { EnableInProcessWriteGate = false };
            var factory = database.CreateFactory(pragmas);
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var store = new SqliteIdempotencyStore(factory, options);
                var granted = await store.TryClaimAsync("ungated-key", "fingerprint", CancellationToken.None).ConfigureAwait(false);

                granted.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);

                await store.CompleteAsync("ungated-key", granted.ClaimToken!, "payload", CancellationToken.None).ConfigureAwait(false);

                var replay = await store.TryClaimAsync("ungated-key", "fingerprint", CancellationToken.None).ConfigureAwait(false);

                replay.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
                replay.Payload.Should().Be("payload");
            }
        }
    }

    /// <summary>
    ///     Verifies that the standalone store falls back to default options when none are supplied.
    /// </summary>
    /// <returns>A task that completes after the default claim and completion succeed.</returns>
    [Fact]
    public async Task Store_NullOptions_ShouldUseDefaults()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                await SqliteIdempotencySchema.EnsureAsync(factory).ConfigureAwait(false);

                var store = new SqliteIdempotencyStore(factory, null, null);
                var granted = await store.TryClaimAsync("default-options-key", null, CancellationToken.None).ConfigureAwait(false);

                granted.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);

                await store.CompleteAsync("default-options-key", granted.ClaimToken!, null, CancellationToken.None).ConfigureAwait(false);

                var replay = await store.TryClaimAsync("default-options-key", null, CancellationToken.None).ConfigureAwait(false);

                replay.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
                replay.Payload.Should().BeNull();
            }
        }
    }

    /// <summary>
    ///     Verifies that the transactional store requires an active transaction in its default mode.
    /// </summary>
    /// <returns>A task that completes after every method rejects the missing transaction.</returns>
    [Fact]
    public async Task TransactionalStore_WithoutAmbientTransaction_ShouldRequireActiveTransaction()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var store = new SqliteTransactionalIdempotencyStore(null, null, options);

                Func<Task> claim = () => store.TryClaimAsync("no-ambient-key", null, CancellationToken.None);
                Func<Task> complete = () => store.CompleteAsync("no-ambient-key", "token", null, CancellationToken.None);
                Func<Task> release = () => store.ReleaseAsync("no-ambient-key", "token", CancellationToken.None);

                await claim.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
                await complete.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
                await release.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that immediate-commit mode writes directly when no ambient transaction is active.
    /// </summary>
    /// <returns>A task that completes after the immediate claim, completion, and release succeed.</returns>
    [Fact]
    public async Task TransactionalStore_AllowImmediateCommitWithoutAmbient_ShouldFallBackToImmediateWrites()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var store = new SqliteTransactionalIdempotencyStore(
                    factory,
                    null,
                    options,
                    SqliteTransactionalWriteMode.AllowImmediateCommit);
                var granted = await store.TryClaimAsync("immediate-key", "fingerprint", CancellationToken.None).ConfigureAwait(false);

                granted.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);

                await store.CompleteAsync("immediate-key", granted.ClaimToken!, "payload", CancellationToken.None).ConfigureAwait(false);

                var replay = await store.TryClaimAsync("immediate-key", "fingerprint", CancellationToken.None).ConfigureAwait(false);

                replay.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
                replay.Payload.Should().Be("payload");

                var releasable = await store.TryClaimAsync("immediate-release-key", null, CancellationToken.None).ConfigureAwait(false);

                await store.ReleaseAsync("immediate-release-key", releasable.ClaimToken!, CancellationToken.None).ConfigureAwait(false);

                var reclaimed = await store.TryClaimAsync("immediate-release-key", null, CancellationToken.None).ConfigureAwait(false);

                reclaimed.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
            }
        }
    }

    /// <summary>
    ///     Verifies that the transactional store commits its claim and payload atomically with the unit of work.
    /// </summary>
    /// <returns>A task that completes after the committed row becomes visible with its payload.</returns>
    [Fact]
    public async Task TransactionalStore_WithAmbientTransaction_ShouldCommitClaimAndPayloadAtomically()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var unitOfWork = new SqliteUnitOfWork(factory);
                await using (unitOfWork.ConfigureAwait(false))
                {
                    var store = new SqliteTransactionalIdempotencyStore(factory, unitOfWork, options);

                    await unitOfWork.BeginAsync().ConfigureAwait(false);

                    var claim = await store.TryClaimAsync("ambient-commit-key", "fingerprint", CancellationToken.None).ConfigureAwait(false);

                    claim.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);

                    await store.CompleteAsync("ambient-commit-key", claim.ClaimToken!, "ambient-payload", CancellationToken.None).ConfigureAwait(false);

                    (await CountAsync(database, $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)} WHERE is_completed = 1;").ConfigureAwait(false)).Should().Be(0);

                    await unitOfWork.CommitAsync().ConfigureAwait(false);

                    (await CountAsync(
                        database,
                        $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)} WHERE idempotency_key = 'ambient-commit-key' AND is_completed = 1 AND payload = 'ambient-payload' AND completed_at IS NOT NULL;")
                        .ConfigureAwait(false)).Should().Be(1);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that rolling back the unit of work discards the transactional claim for reclaim.
    /// </summary>
    /// <returns>A task that completes after the rolled-back key is claimed again with a new token.</returns>
    [Fact]
    public async Task TransactionalStore_Rollback_ShouldDiscardClaimAndAllowReclaim()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var unitOfWork = new SqliteUnitOfWork(factory);
                await using (unitOfWork.ConfigureAwait(false))
                {
                    var store = new SqliteTransactionalIdempotencyStore(factory, unitOfWork, options);

                    await unitOfWork.BeginAsync().ConfigureAwait(false);

                    var rolledBack = await store.TryClaimAsync("ambient-rollback-key", "fingerprint", CancellationToken.None).ConfigureAwait(false);

                    rolledBack.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);

                    await unitOfWork.RollbackAsync().ConfigureAwait(false);

                    (await CountAsync(database, $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)};").ConfigureAwait(false)).Should().Be(0);

                    await unitOfWork.BeginAsync().ConfigureAwait(false);

                    var retry = await store.TryClaimAsync("ambient-rollback-key", "fingerprint", CancellationToken.None).ConfigureAwait(false);

                    retry.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
                    retry.ClaimToken.Should().NotBe(rolledBack.ClaimToken);

                    await unitOfWork.RollbackAsync().ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that an ambient release in immediate-commit mode is deferred until after commit.
    /// </summary>
    /// <returns>A task that completes after the row survives until commit and is then removed.</returns>
    [Fact]
    public async Task TransactionalStore_AmbientReleaseWithImmediateCommit_ShouldDeferUntilAfterCommit()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var unitOfWork = new SqliteUnitOfWork(factory);
                await using (unitOfWork.ConfigureAwait(false))
                {
                    var store = new SqliteTransactionalIdempotencyStore(
                        factory,
                        unitOfWork,
                        options,
                        SqliteTransactionalWriteMode.AllowImmediateCommit);

                    await unitOfWork.BeginAsync().ConfigureAwait(false);

                    var granted = await store.TryClaimAsync("deferred-release-key", null, CancellationToken.None).ConfigureAwait(false);

                    granted.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);

                    await store.ReleaseAsync("deferred-release-key", granted.ClaimToken!, CancellationToken.None).ConfigureAwait(false);

                    (await CountInTransactionAsync(
                        unitOfWork,
                        $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)} WHERE idempotency_key = 'deferred-release-key';",
                        CancellationToken.None).ConfigureAwait(false)).Should().Be(1);

                    await unitOfWork.CommitAsync().ConfigureAwait(false);

                    (await CountAsync(database, $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)};").ConfigureAwait(false)).Should().Be(0);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that an ambient release deletes inline when a transaction is required.
    /// </summary>
    /// <returns>A task that completes after the row is removed inside the transaction.</returns>
    [Fact]
    public async Task TransactionalStore_AmbientReleaseRequiringTransaction_ShouldDeleteInline()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var unitOfWork = new SqliteUnitOfWork(factory);
                await using (unitOfWork.ConfigureAwait(false))
                {
                    var store = new SqliteTransactionalIdempotencyStore(factory, unitOfWork, options);

                    await unitOfWork.BeginAsync().ConfigureAwait(false);

                    var granted = await store.TryClaimAsync("inline-release-key", null, CancellationToken.None).ConfigureAwait(false);

                    granted.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);

                    await store.ReleaseAsync("inline-release-key", granted.ClaimToken!, CancellationToken.None).ConfigureAwait(false);

                    (await CountInTransactionAsync(
                        unitOfWork,
                        $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)} WHERE idempotency_key = 'inline-release-key';",
                        CancellationToken.None).ConfigureAwait(false)).Should().Be(0);

                    await unitOfWork.CommitAsync().ConfigureAwait(false);

                    (await CountAsync(database, $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)};").ConfigureAwait(false)).Should().Be(0);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that beginning twice keeps the single active unit-of-work transaction.
    /// </summary>
    /// <returns>A task that completes after the repeated begin is asserted.</returns>
    [Fact]
    public async Task UnitOfWork_BeginTwice_ShouldKeepSingleTransaction()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var unitOfWork = new SqliteUnitOfWork(factory);
                await using (unitOfWork.ConfigureAwait(false))
                {
                    await unitOfWork.BeginAsync().ConfigureAwait(false);

                    var first = unitOfWork.Transaction;

                    await unitOfWork.BeginAsync().ConfigureAwait(false);

                    unitOfWork.Transaction.Should().BeSameAs(first);
                    unitOfWork.TryGetCurrent(out _, out _).Should().BeTrue();

                    await unitOfWork.RollbackAsync().ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that idle commit, rollback, and dispose complete without error and expose no transaction.
    /// </summary>
    /// <returns>A task that completes after the idle operations are asserted.</returns>
    [Fact]
    public async Task UnitOfWork_IdleCommitRollbackDispose_ShouldCompleteWithoutError()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var unitOfWork = new SqliteUnitOfWork(factory);

                unitOfWork.TryGetCurrent(out _, out _).Should().BeFalse();
                unitOfWork.Connection.Should().BeNull();
                unitOfWork.Transaction.Should().BeNull();

                await unitOfWork.CommitAsync().ConfigureAwait(false);
                await unitOfWork.RollbackAsync().ConfigureAwait(false);

                unitOfWork.Dispose();

                unitOfWork.TryGetCurrent(out _, out _).Should().BeFalse();
            }
        }
    }

    /// <summary>
    ///     Verifies that the unit of work rejects a <see langword="null" /> connection factory.
    /// </summary>
    [Fact]
    public void UnitOfWork_WithNullFactory_ShouldThrowArgumentNullException()
    {
        Action act = () => _ = new SqliteUnitOfWork(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies that beginning with a cancelled token observes cancellation.
    /// </summary>
    /// <returns>A task that completes after cancellation is asserted.</returns>
    [Fact]
    public async Task UnitOfWork_BeginCanceled_ShouldThrowOperationCanceledException()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var unitOfWork = new SqliteUnitOfWork(factory);
                await using (unitOfWork.ConfigureAwait(false))
                {
                    Func<Task> act = () => unitOfWork.BeginAsync(new CancellationToken(canceled: true));

                    await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that composing the idempotency store without a connection fails configuration.
    /// </summary>
    [Fact]
    public void Composition_MissingIdempotencyConnection_ShouldThrowConfigurationException()
    {
        var services = new ServiceCollection();

        Action compose = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddCommands(builder =>
            {
                builder.UseSqliteIdempotencyStore(static sqlite => sqlite.DisableSchemaInitialization());
            });
        });

        compose.Should().Throw<DurableStorageConfigurationException>();
    }

    /// <summary>
    ///     Verifies that composing the idempotency store with a non-positive timeout fails configuration.
    /// </summary>
    [Fact]
    public void Composition_InvalidOptions_ShouldThrowArgumentOutOfRangeException()
    {
        var services = new ServiceCollection();

        Action compose = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddCommands(builder =>
            {
                builder.UseSqliteIdempotencyStore(static sqlite =>
                {
                    sqlite.UseConnectionString("Data Source=SqliteCommandsOptionsAndEdgeTests.db");
                    sqlite.UseOptions(new SqliteIdempotencyStoreOptions { ClaimTimeout = TimeSpan.Zero });
                    sqlite.DisableSchemaInitialization();
                });
            });
        });

        compose.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    ///     Verifies that the connection-string idempotency overload registers a singleton separately committed store.
    /// </summary>
    /// <returns>A task that completes after the singleton registration and a functional claim are asserted.</returns>
    [Fact]
    public async Task Composition_ConnectionStringIdempotencyStore_ShouldRegisterSingletonStore()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var services = new ServiceCollection();
            services.AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddCommands(builder => builder.UseSqliteIdempotencyStore(database.ConnectionString));
            });
            var provider = services.BuildServiceProvider();
            await using (provider.ConfigureAwait(false))
            {
                var factory = provider.GetRequiredService<SqliteConnectionFactory>();

                await SqliteIdempotencySchema.EnsureAsync(factory).ConfigureAwait(false);

                using var firstScope = provider.CreateScope();
                using var secondScope = provider.CreateScope();
                var first = firstScope.ServiceProvider.GetRequiredService<IIdempotencyStore>();
                var second = secondScope.ServiceProvider.GetRequiredService<IIdempotencyStore>();

                first.Should().BeOfType<SqliteIdempotencyStore>();
                first.Should().BeSameAs(second);
                (first is ISeparatelyCommittedIdempotencyStore).Should().BeTrue();
                firstScope.ServiceProvider.GetService<SqliteIdempotencySchemaInitializer>().Should().NotBeNull();
                firstScope.ServiceProvider.GetRequiredService<SqliteIdempotencySchemaDiagnosticCheck>().Should().NotBeNull();

                var claim = await first.TryClaimAsync("composed-singleton-key", null, CancellationToken.None).ConfigureAwait(false);

                claim.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
            }
        }
    }

    /// <summary>
    ///     Verifies that the connection-string unit-of-work overload resolves scoped services and flows pragma options.
    /// </summary>
    /// <returns>A task that completes after the scoped registrations and a begin-commit cycle are asserted.</returns>
    [Fact]
    public async Task Composition_ConnectionStringUnitOfWork_ShouldResolveScopedServicesAndFlowPragmas()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var pragmas = new SqlitePragmaOptions { BusyTimeoutMs = 4242 };
            var services = new ServiceCollection();
            services.AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddCommands(builder => builder.UseSqliteUnitOfWork(database.ConnectionString, pragmas));
            });
            var provider = services.BuildServiceProvider();
            await using (provider.ConfigureAwait(false))
            {
                using var scope = provider.CreateScope();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<SqliteUnitOfWork>();
                var boundary = scope.ServiceProvider.GetRequiredService<IUnitOfWorkBoundary>();
                var transactionProvider = scope.ServiceProvider.GetRequiredService<ISqliteTransactionProvider>();

                boundary.Should().BeSameAs(unitOfWork);
                transactionProvider.Should().BeSameAs(unitOfWork);
                scope.ServiceProvider.GetRequiredService<SqliteConnectionFactory>().PragmaOptions.BusyTimeoutMs.Should().Be(4242);

                await unitOfWork.BeginAsync().ConfigureAwait(false);

                unitOfWork.TryGetCurrent(out _, out _).Should().BeTrue();

                await unitOfWork.CommitAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the parameterless unit-of-work overload resolves its factory from the container.
    /// </summary>
    /// <returns>A task that completes after the container-backed unit of work is asserted.</returns>
    [Fact]
    public async Task Composition_ParameterlessUnitOfWork_ShouldResolveFactoryFromContainer()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            var services = new ServiceCollection();
            services.AddSingleton(factory);
            services.AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddCommands(static builder => builder.UseSqliteUnitOfWork());
            });
            var provider = services.BuildServiceProvider();
            await using (provider.ConfigureAwait(false))
            {
                using var scope = provider.CreateScope();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<SqliteUnitOfWork>();

                scope.ServiceProvider.GetRequiredService<IUnitOfWorkBoundary>().Should().BeSameAs(unitOfWork);
                scope.ServiceProvider.GetRequiredService<ISqliteTransactionProvider>().Should().BeSameAs(unitOfWork);

                await unitOfWork.BeginAsync().ConfigureAwait(false);

                unitOfWork.TryGetCurrent(out _, out _).Should().BeTrue();

                await unitOfWork.RollbackAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that ambient registration resolves a scoped transactional store without separate commit semantics.
    /// </summary>
    /// <returns>A task that completes after the scoped registration is asserted.</returns>
    [Fact]
    public async Task Composition_AmbientStore_ShouldRegisterScopedTransactionalStore()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions();

                await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var services = new ServiceCollection();
                services.AddLiteBus(registry =>
                {
                    registry.AddMessaging(_ => { });
                    registry.AddCommands(builder =>
                    {
                        builder.UseSqliteUnitOfWork(factory);
                        builder.UseSqliteIdempotencyStore(sqlite =>
                        {
                            sqlite.UseConnectionFactory(factory);
                            sqlite.UseOptions(options);
                            sqlite.DisableSchemaInitialization();
                            sqlite.EnableAmbientTransactionProvider();
                        });
                    });
                });
                var provider = services.BuildServiceProvider();
                await using (provider.ConfigureAwait(false))
                {
                    using var firstScope = provider.CreateScope();
                    using var secondScope = provider.CreateScope();
                    var first = firstScope.ServiceProvider.GetRequiredService<IIdempotencyStore>();
                    var second = secondScope.ServiceProvider.GetRequiredService<IIdempotencyStore>();

                    first.Should().BeOfType<SqliteTransactionalIdempotencyStore>();
                    first.Should().NotBeSameAs(second);
                    (first is ISeparatelyCommittedIdempotencyStore).Should().BeFalse();
                    firstScope.ServiceProvider.GetService<SqliteIdempotencySchemaInitializer>().Should().BeNull();
                    firstScope.ServiceProvider.GetRequiredService<SqliteIdempotencySchemaDiagnosticCheck>().Should().NotBeNull();
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that ambient registration without a connection resolves but rejects writes without a transaction.
    /// </summary>
    /// <returns>A task that completes after the rejected write is asserted.</returns>
    [Fact]
    public async Task Composition_AmbientStoreWithoutConnection_ShouldResolveButRejectWrites()
    {
        var services = new ServiceCollection();
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddCommands(builder =>
            {
                builder.UseSqliteIdempotencyStore(static sqlite =>
                {
                    sqlite.EnableAmbientTransactionProvider();
                    sqlite.DisableSchemaInitialization();
                });
            });
        });
        var provider = services.BuildServiceProvider();
        await using (provider.ConfigureAwait(false))
        {
            using var scope = provider.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<IIdempotencyStore>();

            store.Should().BeOfType<SqliteTransactionalIdempotencyStore>();

            Func<Task> act = () => store.TryClaimAsync("ambient-without-connection", null, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that explicit connection options register a functional singleton store.
    /// </summary>
    /// <returns>A task that completes after the functional claim is asserted.</returns>
    [Fact]
    public async Task Composition_ConnectionOptions_ShouldRegisterStore()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var services = new ServiceCollection();
            services.AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddCommands(builder =>
                {
                    builder.UseSqliteIdempotencyStore(sqlite =>
                    {
                        sqlite.UseConnectionOptions(new SqliteConnectionOptions { ConnectionString = database.ConnectionString });
                        sqlite.DisableSchemaInitialization();
                    });
                });
            });
            var provider = services.BuildServiceProvider();
            await using (provider.ConfigureAwait(false))
            {
                var factory = provider.GetRequiredService<SqliteConnectionFactory>();

                await SqliteIdempotencySchema.EnsureAsync(factory).ConfigureAwait(false);

                using var scope = provider.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<IIdempotencyStore>();

                store.Should().BeOfType<SqliteIdempotencyStore>();

                var claim = await store.TryClaimAsync("connection-options-key", null, CancellationToken.None).ConfigureAwait(false);

                claim.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
            }
        }
    }

    /// <summary>
    ///     Verifies that a caller-supplied open connection registers a functional singleton store.
    /// </summary>
    /// <returns>A task that completes after the functional claim is asserted.</returns>
    [Fact]
    public async Task Composition_ExistingConnection_ShouldRegisterStore()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            using var connection = await database.OpenConnectionAsync().ConfigureAwait(false);
            var services = new ServiceCollection();
            services.AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddCommands(builder =>
                {
                    builder.UseSqliteIdempotencyStore(sqlite =>
                    {
                        sqlite.UseExistingConnection(connection);
                        sqlite.DisableSchemaInitialization();
                    });
                });
            });
            var provider = services.BuildServiceProvider();
            await using (provider.ConfigureAwait(false))
            {
                var factory = provider.GetRequiredService<SqliteConnectionFactory>();

                await SqliteIdempotencySchema.EnsureAsync(factory).ConfigureAwait(false);

                using var scope = provider.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<IIdempotencyStore>();
                var claim = await store.TryClaimAsync("existing-connection-key", null, CancellationToken.None).ConfigureAwait(false);

                claim.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
            }
        }
    }

    /// <summary>
    ///     Verifies that custom options flow to the registration and the store writes to the custom table.
    /// </summary>
    /// <returns>A task that completes after the custom table claim and replay are asserted.</returns>
    [Fact]
    public async Task Composition_CustomOptions_ShouldFlowToRegistrationAndCustomTable()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteIdempotencyStoreOptions
                {
                    TableName = "composed_custom_keys",
                    ClaimTimeout = TimeSpan.FromMinutes(2)
                };
                var services = new ServiceCollection();
                services.AddLiteBus(registry =>
                {
                    registry.AddMessaging(_ => { });
                    registry.AddCommands(builder =>
                    {
                        builder.UseSqliteIdempotencyStore(sqlite =>
                        {
                            sqlite.UseConnectionFactory(factory);
                            sqlite.UseOptions(options);
                        });
                    });
                });
                var provider = services.BuildServiceProvider();
                await using (provider.ConfigureAwait(false))
                {
                    var registration = provider.GetRequiredService<SqliteIdempotencyStoreRegistration>();

                    registration.Options.Should().BeSameAs(options);

                    await SqliteIdempotencySchema.EnsureAsync(factory, options).ConfigureAwait(false);

                    using var scope = provider.CreateScope();
                    var store = scope.ServiceProvider.GetRequiredService<IIdempotencyStore>();
                    var granted = await store.TryClaimAsync("custom-options-key", null, CancellationToken.None).ConfigureAwait(false);

                    granted.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);

                    await store.CompleteAsync("custom-options-key", granted.ClaimToken!, "custom-payload", CancellationToken.None).ConfigureAwait(false);

                    (await CountAsync(database, $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)} WHERE is_completed = 1;").ConfigureAwait(false)).Should().Be(1);

                    var replay = await store.TryClaimAsync("custom-options-key", null, CancellationToken.None).ConfigureAwait(false);

                    replay.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
                    replay.Payload.Should().Be("custom-payload");
                }
            }
        }
    }

    /// <summary>
    ///     Counts rows selected by a statement through an independent connection.
    /// </summary>
    /// <param name="database">The temporary database.</param>
    /// <param name="sql">A statement returning one integer count.</param>
    /// <returns>The selected count.</returns>
    private static async Task<long> CountAsync(SqliteTestDatabase database, string sql)
    {
        var result = await database.ExecuteScalarAsync(sql).ConfigureAwait(false);
        return Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Counts rows selected by a statement inside the active unit-of-work transaction.
    /// </summary>
    /// <param name="unitOfWork">The active unit of work.</param>
    /// <param name="sql">A statement returning one integer count.</param>
    /// <param name="cancellationToken">A token that cancels the statement.</param>
    /// <returns>The selected count.</returns>
    private static async Task<long> CountInTransactionAsync(SqliteUnitOfWork unitOfWork, string sql, CancellationToken cancellationToken)
    {
        unitOfWork.TryGetCurrent(out var connection, out var transaction).Should().BeTrue();
        using var command = connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Ages an unsettled claim past its timeout so the next claim takes it over.
    /// </summary>
    /// <param name="factory">The connection factory used to backdate the claim.</param>
    /// <param name="tableName">The quoted idempotency keys table name.</param>
    /// <param name="key">The scoped idempotency key.</param>
    /// <param name="claimTimeout">The timeout the aged claim must exceed.</param>
    /// <returns>A task that completes after the claim is backdated.</returns>
    private static async Task ExpireClaimAsync(SqliteConnectionFactory factory, string tableName, string key, TimeSpan claimTimeout)
    {
        var expiredTicks = DateTime.UtcNow.Subtract(claimTimeout).Subtract(TimeSpan.FromMinutes(1)).Ticks;

        await factory.ExecuteWriteAsync(
            async (connection, transaction, ct) =>
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = $"""
                                       UPDATE {tableName}
                                       SET claimed_at = @expiredTicks
                                       WHERE idempotency_key = @key
                                         AND is_completed = 0;
                                       """;
                command.Parameters.AddWithValue("@expiredTicks", expiredTicks);
                command.Parameters.AddWithValue("@key", key);
                await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            },
            CancellationToken.None).ConfigureAwait(false);
    }
}
