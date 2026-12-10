using LiteBus.Commands;
using LiteBus.Commands.Recurring;
using LiteBus.Commands.Recurring.Storage.Sqlite;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.IntegrationTests.Sqlite.Commands;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using System.Collections;
using System.Globalization;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Recurring;

/// <summary>
///     Verifies SQLite recurring lease options, builders, registration, schemas, diagnostics, and store edge cases.
/// </summary>
public sealed class SqliteRecurringOptionsAndBuilderTests
{
    /// <summary>
    ///     Verifies that default lease options expose the expected table names and startup flags.
    /// </summary>
    /// <returns>A task that completes after the defaults are asserted.</returns>
    [Fact]
    public async Task Options_Defaults_ShouldExposeExpectedTableNamesAndFlags()
    {
        var options = new SqliteRecurringLeaseOptions();

        options.TableName.Should().Be("litebus_recurring_leases");
        options.OccurrenceTableName.Should().Be("litebus_recurring_occurrences");
        options.EnsureSchemaCreationOnStartup.Should().BeTrue();
        options.ValidateSchemaCreationOnStartup.Should().BeFalse();
        options.LeaseDuration.Should().Be(TimeSpan.FromSeconds(30));
        options.RenewInterval.Should().BeNull();
        options.EffectiveRenewInterval.Should().Be(TimeSpan.FromSeconds(10));

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating default options succeeds.
    /// </summary>
    /// <returns>A task that completes after validation succeeds.</returns>
    [Fact]
    public async Task Options_Validate_ShouldAcceptDefaults()
    {
        var options = new SqliteRecurringLeaseOptions();
        var act = () => options.Validate();

        act.Should().NotThrow();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating a non-positive lease duration fails.
    /// </summary>
    /// <param name="seconds">The invalid lease duration in seconds.</param>
    /// <returns>A task that completes after the validation failure is asserted.</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Options_Validate_ShouldRejectNonPositiveLeaseDuration(int seconds)
    {
        var options = new SqliteRecurringLeaseOptions { LeaseDuration = TimeSpan.FromSeconds(seconds) };
        var act = () => options.Validate();

        act.Should().Throw<ArgumentOutOfRangeException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating a non-positive renewal interval fails.
    /// </summary>
    /// <returns>A task that completes after the validation failure is asserted.</returns>
    [Fact]
    public async Task Options_Validate_ShouldRejectNonPositiveRenewInterval()
    {
        var options = new SqliteRecurringLeaseOptions
        {
            LeaseDuration = TimeSpan.FromSeconds(30),
            RenewInterval = TimeSpan.Zero
        };
        var act = () => options.Validate();

        act.Should().Throw<ArgumentOutOfRangeException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating a renewal interval at or above the lease duration fails.
    /// </summary>
    /// <param name="renewSeconds">The invalid renewal interval in seconds.</param>
    /// <returns>A task that completes after the validation failure is asserted.</returns>
    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    public async Task Options_Validate_ShouldRejectRenewIntervalAtOrAboveLeaseDuration(int renewSeconds)
    {
        var options = new SqliteRecurringLeaseOptions
        {
            LeaseDuration = TimeSpan.FromSeconds(30),
            RenewInterval = TimeSpan.FromSeconds(renewSeconds)
        };
        var act = () => options.Validate();

        act.Should().Throw<ArgumentOutOfRangeException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the effective renewal interval defaults to one third of the lease duration.
    /// </summary>
    /// <returns>A task that completes after the derived interval is asserted.</returns>
    [Fact]
    public async Task Options_EffectiveRenewInterval_ShouldDefaultToThirdOfLeaseDuration()
    {
        var options = new SqliteRecurringLeaseOptions { LeaseDuration = TimeSpan.FromSeconds(30) };

        options.EffectiveRenewInterval.Should().Be(TimeSpan.FromTicks(options.LeaseDuration.Ticks / 3));

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the effective renewal interval returns the explicit renewal interval when set.
    /// </summary>
    /// <returns>A task that completes after the explicit interval is asserted.</returns>
    [Fact]
    public async Task Options_EffectiveRenewInterval_ShouldReturnExplicitRenewInterval()
    {
        var options = new SqliteRecurringLeaseOptions
        {
            LeaseDuration = TimeSpan.FromSeconds(30),
            RenewInterval = TimeSpan.FromSeconds(5)
        };

        options.EffectiveRenewInterval.Should().Be(TimeSpan.FromSeconds(5));

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that record copy expressions preserve table names while toggling flags.
    /// </summary>
    /// <returns>A task that completes after the copied options are asserted.</returns>
    [Fact]
    public async Task Options_WithExpressions_ShouldPreserveTableNamesWhileTogglingFlags()
    {
        var options = new SqliteRecurringLeaseOptions { TableName = "custom_leases" };

        var copied = options with
        {
            OccurrenceTableName = "custom_occurrences",
            EnsureSchemaCreationOnStartup = false,
            ValidateSchemaCreationOnStartup = true,
            LeaseDuration = TimeSpan.FromSeconds(45)
        };

        copied.TableName.Should().Be("custom_leases");
        copied.OccurrenceTableName.Should().Be("custom_occurrences");
        copied.EnsureSchemaCreationOnStartup.Should().BeFalse();
        copied.ValidateSchemaCreationOnStartup.Should().BeTrue();
        copied.LeaseDuration.Should().Be(TimeSpan.FromSeconds(45));

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that using a null connection factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Builder_UseConnectionFactory_ShouldThrowWhenFactoryIsNull()
    {
        var builder = new SqliteRecurringLeaseModuleBuilder();
        var act = () => builder.UseConnectionFactory(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that using a connection factory chains on the same builder.
    /// </summary>
    /// <returns>A task that completes after chaining is asserted.</returns>
    [Fact]
    public async Task Builder_UseConnectionFactory_ShouldChainOnTheSameInstance()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var builder = new SqliteRecurringLeaseModuleBuilder();

                builder.UseConnectionFactory(factory).Should().BeSameAs(builder);
            }
        }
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
        var builder = new SqliteRecurringLeaseModuleBuilder();
        var act = () => builder.UseConnectionString(connectionString!);

        act.Should().Throw<ArgumentException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that using connection strings chains on the same builder.
    /// </summary>
    /// <returns>A task that completes after chaining is asserted.</returns>
    [Fact]
    public async Task Builder_UseConnectionString_ShouldChainOnTheSameInstance()
    {
        var builder = new SqliteRecurringLeaseModuleBuilder();

        builder.UseConnectionString("Data Source=:memory:").Should().BeSameAs(builder);
        builder.UseConnectionString("Data Source=:memory:", new SqlitePragmaOptions()).Should().BeSameAs(builder);

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that using null connection options fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Builder_UseConnectionOptions_ShouldThrowWhenOptionsIsNull()
    {
        var builder = new SqliteRecurringLeaseModuleBuilder();
        var act = () => builder.UseConnectionOptions(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that using connection options chains on the same builder.
    /// </summary>
    /// <returns>A task that completes after chaining is asserted.</returns>
    [Fact]
    public async Task Builder_UseConnectionOptions_ShouldChainOnTheSameInstance()
    {
        var builder = new SqliteRecurringLeaseModuleBuilder();
        var options = new SqliteConnectionOptions { ConnectionString = "Data Source=:memory:" };

        builder.UseConnectionOptions(options).Should().BeSameAs(builder);

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that using a null existing connection fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Builder_UseExistingConnection_ShouldThrowWhenConnectionIsNull()
    {
        var builder = new SqliteRecurringLeaseModuleBuilder();
        var act = () => builder.UseExistingConnection(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that wrapping a caller-owned connection chains on the same builder.
    /// </summary>
    /// <returns>A task that completes after the connection overloads are asserted.</returns>
    [Fact]
    public async Task Builder_UseExistingConnection_ShouldChainOnTheSameInstance()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            using var connection = await database.OpenConnectionAsync().ConfigureAwait(false);
            var builder = new SqliteRecurringLeaseModuleBuilder();

            builder.UseExistingConnection(connection).Should().BeSameAs(builder);
            builder.UseExistingConnection(connection, new SqlitePragmaOptions()).Should().BeSameAs(builder);
        }
    }

    /// <summary>
    ///     Verifies that using null lease options fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Builder_UseOptions_ShouldThrowWhenOptionsIsNull()
    {
        var builder = new SqliteRecurringLeaseModuleBuilder();
        var act = () => builder.UseOptions(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that using lease options replaces the builder options.
    /// </summary>
    /// <returns>A task that completes after the replaced options are asserted.</returns>
    [Fact]
    public async Task Builder_UseOptions_ShouldReplaceOptions()
    {
        var builder = new SqliteRecurringLeaseModuleBuilder();
        var options = new SqliteRecurringLeaseOptions { TableName = "custom_leases" };

        builder.UseOptions(options).Should().BeSameAs(builder);
        builder.Options.Should().BeSameAs(options);

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that disabling schema initialization suppresses startup tasks.
    /// </summary>
    /// <returns>A task that completes after the suppressed startup tasks are asserted.</returns>
    [Fact]
    public async Task Builder_DisableSchemaInitialization_ShouldSuppressStartupTasks()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var module = new SqliteRecurringLeaseModule(sqlite =>
                {
                    sqlite.UseConnectionFactory(factory);
                    sqlite.DisableSchemaInitialization();
                });
                var configuration = new FakeModuleConfiguration();

                module.Build(configuration);

                configuration.StartupTasks.Should().BeEmpty();
                configuration.DiagnosticChecks.Should().HaveCount(2);
            }
        }
    }

    /// <summary>
    ///     Verifies that the default builder registers both schema startup tasks.
    /// </summary>
    /// <returns>A task that completes after the startup tasks are asserted.</returns>
    [Fact]
    public async Task Builder_Default_ShouldRegisterBothSchemaStartupTasks()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var module = new SqliteRecurringLeaseModule(sqlite => sqlite.UseConnectionFactory(factory));
                var configuration = new FakeModuleConfiguration();

                module.Build(configuration);

                configuration.StartupTasks.Should().Contain(typeof(SqliteRecurringLeaseSchemaInitializer));
                configuration.StartupTasks.Should().Contain(typeof(SqliteRecurringOccurrenceSchemaInitializer));
            }
        }
    }

    /// <summary>
    ///     Verifies that the store registration exposes its factory and options.
    /// </summary>
    /// <returns>A task that completes after the registration is asserted.</returns>
    [Fact]
    public async Task Registration_ShouldExposeFactoryAndOptions()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                var registration = new SqliteRecurringLeaseRegistration(factory, options);

                registration.ConnectionFactory.Should().BeSameAs(factory);
                registration.Options.Should().BeSameAs(options);
            }
        }
    }

    /// <summary>
    ///     Verifies that creating a registration without a factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Registration_ShouldThrowWhenFactoryIsNull()
    {
        var act = () => new SqliteRecurringLeaseRegistration(null!, new SqliteRecurringLeaseOptions());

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
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var act = () => new SqliteRecurringLeaseRegistration(factory, null!);

                act.Should().Throw<ArgumentNullException>();
            }
        }
    }

    /// <summary>
    ///     Verifies that creating a lease module without a builder action fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Module_ShouldThrowWhenBuilderIsNull()
    {
        var act = () => new SqliteRecurringLeaseModule(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that building a lease module without configuration fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Module_Build_ShouldThrowWhenConfigurationIsNull()
    {
        var module = new SqliteRecurringLeaseModule(_ => { });
        var act = () => module.Build(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that building a lease module without a connection fails with a storage configuration error.
    /// </summary>
    /// <returns>A task that completes after the missing connection is reported.</returns>
    [Fact]
    public async Task Module_BuildWithoutConnection_ShouldThrowStorageConfigurationError()
    {
        var module = new SqliteRecurringLeaseModule(sqlite => sqlite.UseOptions(new SqliteRecurringLeaseOptions()));
        var configuration = new FakeModuleConfiguration();
        var act = () =>
        {
            module.Build(configuration);
            foreach (var validate in configuration.CompositionValidations)
            {
                validate();
            }
        };

        act.Should().Throw<DurableStorageConfigurationException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that building without a connection succeeds once shared SQLite defaults are present, and running
    ///     the recorded composition validations registers the lease and occurrence stores from those defaults.
    /// </summary>
    /// <returns>A task that completes after the registrations are asserted.</returns>
    [Fact]
    public async Task Module_BuildWithSharedDefaultsRegisteredLater_ShouldRegisterLeaseAndOccurrenceStores()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var module = new SqliteRecurringLeaseModule(sqlite => sqlite.UseOptions(new SqliteRecurringLeaseOptions()));
        var configuration = new FakeModuleConfiguration();

        module.Build(configuration);
        configuration.SetContext(new SqliteStorageDefaults { ConnectionFactory = factory });

        foreach (var validate in configuration.CompositionValidations)
        {
            validate();
        }

        configuration.DependencyRegistry.Any(descriptor => descriptor.DependencyType == typeof(IRecurringCommandLease)).Should().BeTrue();
        configuration.DependencyRegistry.Any(descriptor => descriptor.DependencyType == typeof(IRecurringOccurrenceStore)).Should().BeTrue();
        configuration.DependencyRegistry.Any(descriptor => descriptor.DependencyType == typeof(SqliteRecurringLeaseRegistration)).Should().BeTrue();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that building a lease module with invalid options fails validation.
    /// </summary>
    /// <returns>A task that completes after the invalid options are reported.</returns>
    [Fact]
    public async Task Module_BuildWithInvalidOptions_ShouldThrowOutOfRange()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var module = new SqliteRecurringLeaseModule(sqlite =>
                {
                    sqlite.UseConnectionFactory(factory);
                    sqlite.UseOptions(new SqliteRecurringLeaseOptions { LeaseDuration = TimeSpan.Zero });
                });
                var configuration = new FakeModuleConfiguration();
                var act = () => module.Build(configuration);

                act.Should().Throw<ArgumentOutOfRangeException>();
            }
        }
    }

    /// <summary>
    ///     Verifies that building a lease module registers the lease, the occurrence store, and both probes.
    /// </summary>
    /// <returns>A task that completes after the registrations are asserted.</returns>
    [Fact]
    public async Task Module_BuildWithFactory_ShouldRegisterLeaseOccurrenceAndProbes()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var module = new SqliteRecurringLeaseModule(sqlite => sqlite.UseConnectionFactory(factory));
                var configuration = new FakeModuleConfiguration();

                module.Build(configuration);

                configuration.DependencyRegistry.Any(descriptor => descriptor.DependencyType == typeof(SqliteRecurringLeaseRegistration)).Should().BeTrue();
                configuration.DependencyRegistry.Any(descriptor => descriptor.DependencyType == typeof(IRecurringCommandLease)).Should().BeTrue();
                configuration.DependencyRegistry.Any(descriptor => descriptor.DependencyType == typeof(IRecurringOccurrenceStore)).Should().BeTrue();
                configuration.DependencyRegistry.Any(descriptor => descriptor.DependencyType == typeof(SqliteRecurringLeaseSchemaDiagnosticCheck)).Should().BeTrue();
                configuration.DependencyRegistry.Any(descriptor => descriptor.DependencyType == typeof(SqliteRecurringOccurrenceSchemaDiagnosticCheck)).Should().BeTrue();
                configuration.DiagnosticChecks.Should().HaveCount(2);
                configuration.DiagnosticChecks.Should().Contain(check => check.Name == SqliteRecurringLeaseSchemaDiagnosticCheck.CheckName);
                configuration.DiagnosticChecks.Should().Contain(check => check.Name == SqliteRecurringOccurrenceSchemaDiagnosticCheck.CheckName);
            }
        }
    }

    /// <summary>
    ///     Verifies that calling the parameterless lease extension without a builder fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task UseSqliteRecurringLease_Parameterless_ShouldThrowWhenBuilderIsNull()
    {
        var act = () => ((CommandModuleBuilder) null!).UseSqliteRecurringLease();

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the parameterless lease extension registers a child module.
    /// </summary>
    /// <returns>A task that completes after the child module is asserted.</returns>
    [Fact]
    public async Task UseSqliteRecurringLease_Parameterless_ShouldRegisterChildModule()
    {
        var builder = new CommandModuleBuilder();

        builder.UseSqliteRecurringLease().Should().BeSameAs(builder);
        builder.CollectSubModules().Should().ContainSingle().Which.Should().BeOfType<SqliteRecurringLeaseModule>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that calling the connection string lease extension without a builder fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task UseSqliteRecurringLease_ConnectionString_ShouldThrowWhenBuilderIsNull()
    {
        var act = () => ((CommandModuleBuilder) null!).UseSqliteRecurringLease("Data Source=:memory:");

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that calling the connection string lease extension with an invalid connection string fails.
    /// </summary>
    /// <param name="connectionString">The invalid connection string.</param>
    /// <returns>A task that completes after the guard is asserted.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task UseSqliteRecurringLease_ConnectionString_ShouldThrowWhenConnectionStringIsInvalid(string? connectionString)
    {
        var builder = new CommandModuleBuilder();
        var act = () => builder.UseSqliteRecurringLease(connectionString!);

        act.Should().Throw<ArgumentException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the connection string lease extension registers a child module.
    /// </summary>
    /// <returns>A task that completes after the child module is asserted.</returns>
    [Fact]
    public async Task UseSqliteRecurringLease_ConnectionString_ShouldRegisterChildModule()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var builder = new CommandModuleBuilder();

            builder.UseSqliteRecurringLease(database.ConnectionString).Should().BeSameAs(builder);
            builder.UseSqliteRecurringLease(database.ConnectionString, new SqlitePragmaOptions()).Should().BeSameAs(builder);
            builder.CollectSubModules().Should().HaveCount(2);
        }
    }

    /// <summary>
    ///     Verifies that calling the factory lease extension without a builder fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task UseSqliteRecurringLease_Factory_ShouldThrowWhenBuilderIsNull()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var act = () => ((CommandModuleBuilder) null!).UseSqliteRecurringLease(factory);

                act.Should().Throw<ArgumentNullException>();
            }
        }
    }

    /// <summary>
    ///     Verifies that calling the factory lease extension without a factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task UseSqliteRecurringLease_Factory_ShouldThrowWhenFactoryIsNull()
    {
        var builder = new CommandModuleBuilder();
        var act = () => builder.UseSqliteRecurringLease((SqliteConnectionFactory) null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the factory lease extension registers a child module.
    /// </summary>
    /// <returns>A task that completes after the child module is asserted.</returns>
    [Fact]
    public async Task UseSqliteRecurringLease_Factory_ShouldRegisterChildModule()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var builder = new CommandModuleBuilder();

                builder.UseSqliteRecurringLease(factory).Should().BeSameAs(builder);
                builder.CollectSubModules().Should().ContainSingle().Which.Should().BeOfType<SqliteRecurringLeaseModule>();
            }
        }
    }

    /// <summary>
    ///     Verifies that calling the configure lease extension without a builder fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task UseSqliteRecurringLease_Configure_ShouldThrowWhenBuilderIsNull()
    {
        var act = () => ((CommandModuleBuilder) null!).UseSqliteRecurringLease(_ => { });

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that calling the configure lease extension without configuration fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task UseSqliteRecurringLease_Configure_ShouldThrowWhenConfigureIsNull()
    {
        var builder = new CommandModuleBuilder();
        var act = () => builder.UseSqliteRecurringLease((Action<SqliteRecurringLeaseModuleBuilder>) null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the configure lease extension registers a child module.
    /// </summary>
    /// <returns>A task that completes after the child module is asserted.</returns>
    [Fact]
    public async Task UseSqliteRecurringLease_Configure_ShouldRegisterChildModule()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var builder = new CommandModuleBuilder();

            builder.UseSqliteRecurringLease(sqlite => sqlite.UseConnectionString(database.ConnectionString)).Should().BeSameAs(builder);
            builder.CollectSubModules().Should().ContainSingle().Which.Should().BeOfType<SqliteRecurringLeaseModule>();
        }
    }

    /// <summary>
    ///     Verifies that creating a lease without a factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Lease_Constructor_ShouldThrowWhenFactoryIsNull()
    {
        var act = () => new SqliteRecurringCommandLease(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that creating a lease with invalid timing fails validation.
    /// </summary>
    /// <returns>A task that completes after the validation failure is asserted.</returns>
    [Fact]
    public async Task Lease_Constructor_ShouldThrowWhenOptionsAreInvalid()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var zeroDuration = () => new SqliteRecurringCommandLease(factory, new SqliteRecurringLeaseOptions { LeaseDuration = TimeSpan.Zero });
                var renewTooLong = () => new SqliteRecurringCommandLease(factory, new SqliteRecurringLeaseOptions
                {
                    LeaseDuration = TimeSpan.FromSeconds(30),
                    RenewInterval = TimeSpan.FromSeconds(30)
                });

                zeroDuration.Should().Throw<ArgumentOutOfRangeException>();
                renewTooLong.Should().Throw<ArgumentOutOfRangeException>();
            }
        }
    }

    /// <summary>
    ///     Verifies that creating a lease accepts a null logger and clock.
    /// </summary>
    /// <returns>A task that completes after the accepted nulls are asserted.</returns>
    [Fact]
    public async Task Lease_Constructor_ShouldAcceptNullLoggerAndTimeProvider()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var act = () => new SqliteRecurringCommandLease(factory, new SqliteRecurringLeaseOptions(), null, null);

                act.Should().NotThrow();
            }
        }
    }

    /// <summary>
    ///     Verifies that acquiring a lease with an invalid name fails.
    /// </summary>
    /// <param name="leaseName">The invalid lease name.</param>
    /// <returns>A task that completes after the guard is asserted.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Lease_TryAcquire_ShouldThrowWhenLeaseNameIsInvalid(string? leaseName)
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions
                {
                    LeaseDuration = TimeSpan.FromSeconds(30),
                    RenewInterval = TimeSpan.FromSeconds(5)
                };
                await SqliteRecurringLeaseSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var lease = new SqliteRecurringCommandLease(factory, options);

                Func<Task> act = () => lease.TryAcquireAsync(leaseName!, CancellationToken.None);

                await act.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that disposing a lease without acquiring completes without touching storage.
    /// </summary>
    /// <returns>A task that completes after disposal is asserted.</returns>
    [Fact]
    public async Task Lease_DisposeAsync_ShouldCompleteWithoutRow()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                await SqliteRecurringLeaseSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var lease = new SqliteRecurringCommandLease(factory, options);

                await lease.DisposeAsync().ConfigureAwait(false);

                (await CountRowsAsync(database, options.TableName).ConfigureAwait(false)).Should().Be(0);
            }
        }
    }

    /// <summary>
    ///     Verifies that the first contender wins a lease while the second contender receives no handle.
    /// </summary>
    /// <returns>A task that completes after both acquisition attempts are asserted.</returns>
    [Fact]
    public async Task Lease_TryAcquire_ShouldGrantFirstContenderAndBlockSecond()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions
                {
                    LeaseDuration = TimeSpan.FromSeconds(60),
                    RenewInterval = TimeSpan.FromSeconds(30)
                };
                await SqliteRecurringLeaseSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var first = new SqliteRecurringCommandLease(factory, options);
                var second = new SqliteRecurringCommandLease(factory, options);
                const string leaseName = "options-builder-first-wins";

                var winner = await first.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                winner.Should().NotBeNull();
                await using (winner!.ConfigureAwait(false))
                {
                    var blocked = await second.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);

                    blocked.Should().BeNull();
                    winner.LeaseLost.IsCancellationRequested.Should().BeFalse();
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that disposing a lease handle releases the row and permits reacquisition.
    /// </summary>
    /// <returns>A task that completes after the released lease is reacquired.</returns>
    [Fact]
    public async Task Lease_Dispose_ShouldReleaseRowAndPermitReacquire()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions
                {
                    LeaseDuration = TimeSpan.FromSeconds(60),
                    RenewInterval = TimeSpan.FromSeconds(30)
                };
                await SqliteRecurringLeaseSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var lease = new SqliteRecurringCommandLease(factory, options);
                const string leaseName = "options-builder-release";

                var handle = await lease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                handle.Should().NotBeNull();

                await handle!.DisposeAsync().ConfigureAwait(false);

                handle.LeaseLost.IsCancellationRequested.Should().BeFalse();
                (await CountRowsAsync(database, options.TableName).ConfigureAwait(false)).Should().Be(0);

                var reacquired = await lease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                reacquired.Should().NotBeNull();
                await using (reacquired!.ConfigureAwait(false))
                {
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that disposing a lease handle twice releases once and never signals loss.
    /// </summary>
    /// <returns>A task that completes after the second disposal is asserted.</returns>
    [Fact]
    public async Task Lease_DisposeTwice_ShouldReleaseOnceWithoutSignalingLoss()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions
                {
                    LeaseDuration = TimeSpan.FromSeconds(60),
                    RenewInterval = TimeSpan.FromSeconds(30)
                };
                await SqliteRecurringLeaseSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var lease = new SqliteRecurringCommandLease(factory, options);
                const string leaseName = "options-builder-double-dispose";

                var handle = await lease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                handle.Should().NotBeNull();

                await handle!.DisposeAsync().ConfigureAwait(false);
                await handle.DisposeAsync().ConfigureAwait(false);

                handle.LeaseLost.IsCancellationRequested.Should().BeFalse();
                (await CountRowsAsync(database, options.TableName).ConfigureAwait(false)).Should().Be(0);
            }
        }
    }

    /// <summary>
    ///     Verifies that background renewal pushes the persisted expiry forward while the handle is held.
    /// </summary>
    /// <returns>A task that completes after the renewed expiry is observed.</returns>
    [Fact]
    public async Task Lease_Renewal_ShouldExtendExpiryWhileHeld()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions
                {
                    LeaseDuration = TimeSpan.FromSeconds(2),
                    RenewInterval = TimeSpan.FromMilliseconds(100)
                };
                await SqliteRecurringLeaseSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var lease = new SqliteRecurringCommandLease(factory, options);
                const string leaseName = "options-builder-renewal";

                var handle = await lease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                handle.Should().NotBeNull();
                await using (handle!.ConfigureAwait(false))
                {
                    var initialExpiry = await ReadExpiryAsync(database, options.TableName, leaseName).ConfigureAwait(false);

                    await WaitUntilAsync(
                        async () => (await ReadExpiryAsync(database, options.TableName, leaseName).ConfigureAwait(false)) > initialExpiry,
                        TimeSpan.FromSeconds(10)).ConfigureAwait(false);

                    handle.LeaseLost.IsCancellationRequested.Should().BeFalse();
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that a contender takes over a lease row whose expiry has lapsed.
    /// </summary>
    /// <returns>A task that completes after the takeover is asserted.</returns>
    [Fact]
    public async Task Lease_ExpiredRow_ShouldBeTakeableByContender()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions
                {
                    LeaseDuration = TimeSpan.FromSeconds(60),
                    RenewInterval = TimeSpan.FromSeconds(30)
                };
                await SqliteRecurringLeaseSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var first = new SqliteRecurringCommandLease(factory, options);
                var second = new SqliteRecurringCommandLease(factory, options);
                const string leaseName = "options-builder-expiry";

                var handle = await first.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                handle.Should().NotBeNull();

                var tableName = SqliteIdentifier.Quote(options.TableName);
                var expiredTicks = DateTime.UtcNow.Subtract(TimeSpan.FromMinutes(1)).Ticks;
                await database.ExecuteNonQueryAsync(
                    $"UPDATE {tableName} SET expires_at = {expiredTicks.ToString(CultureInfo.InvariantCulture)} WHERE lease_name = '{leaseName}';").ConfigureAwait(false);

                var takeover = await second.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                takeover.Should().NotBeNull();

                await handle!.DisposeAsync().ConfigureAwait(false);
                await takeover!.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that acquiring with an already cancelled token throws.
    /// </summary>
    /// <returns>A task that completes after the cancellation is asserted.</returns>
    [Fact]
    public async Task Lease_TryAcquire_WithCancelledToken_ShouldThrow()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                await SqliteRecurringLeaseSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var lease = new SqliteRecurringCommandLease(factory, options);
                using var cancelled = new CancellationTokenSource();
                cancelled.Cancel();

                Func<Task> act = () => lease.TryAcquireAsync("cancelled-lease", cancelled.Token);

                await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that a lease with a custom table name round-trips through that table.
    /// </summary>
    /// <returns>A task that completes after the custom table round-trip is asserted.</returns>
    [Fact]
    public async Task Lease_WithCustomTableName_ShouldRoundTrip()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions
                {
                    TableName = "custom_recurring_leases",
                    OccurrenceTableName = "custom_recurring_occurrences",
                    LeaseDuration = TimeSpan.FromSeconds(60),
                    RenewInterval = TimeSpan.FromSeconds(30)
                };
                await SqliteRecurringLeaseSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                await SqliteRecurringOccurrenceSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var lease = new SqliteRecurringCommandLease(factory, options);
                const string leaseName = "options-builder-custom-table";

                var handle = await lease.TryAcquireAsync(leaseName, CancellationToken.None).ConfigureAwait(false);
                handle.Should().NotBeNull();
                await using (handle!.ConfigureAwait(false))
                {
                    (await CountRowsAsync(database, options.TableName).ConfigureAwait(false)).Should().Be(1);
                }

                (await CountRowsAsync(database, options.TableName).ConfigureAwait(false)).Should().Be(0);
            }
        }
    }

    /// <summary>
    ///     Verifies that creating an occurrence store without a factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task OccurrenceStore_Constructor_ShouldThrowWhenFactoryIsNull()
    {
        var act = () => new SqliteRecurringOccurrenceStore(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that recording a null occurrence fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task OccurrenceStore_TryRecord_ShouldThrowWhenOccurrenceIsNull()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                await SqliteRecurringOccurrenceSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = new SqliteRecurringOccurrenceStore(factory, options);

                Func<Task> act = async () => await store.TryRecordAsync(null!, CancellationToken.None).ConfigureAwait(false);

                await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that recording an occurrence with an invalid loop name fails.
    /// </summary>
    /// <param name="loopName">The invalid loop name.</param>
    /// <returns>A task that completes after the guard is asserted.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task OccurrenceStore_TryRecord_ShouldThrowWhenLoopNameIsInvalid(string? loopName)
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                await SqliteRecurringOccurrenceSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = new SqliteRecurringOccurrenceStore(factory, options);
                var occurrence = CreateOccurrence(loopName!, null, "key-invalid-loop");

                Func<Task> act = async () => await store.TryRecordAsync(occurrence, CancellationToken.None).ConfigureAwait(false);

                await act.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that recording an occurrence with an invalid occurrence key fails.
    /// </summary>
    /// <param name="occurrenceKey">The invalid occurrence key.</param>
    /// <returns>A task that completes after the guard is asserted.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task OccurrenceStore_TryRecord_ShouldThrowWhenOccurrenceKeyIsInvalid(string? occurrenceKey)
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                await SqliteRecurringOccurrenceSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = new SqliteRecurringOccurrenceStore(factory, options);
                var occurrence = CreateOccurrence("loop-key-guard", null, occurrenceKey!);

                Func<Task> act = async () => await store.TryRecordAsync(occurrence, CancellationToken.None).ConfigureAwait(false);

                await act.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that recording the same occurrence key twice records once and reports the duplicate.
    /// </summary>
    /// <returns>A task that completes after the duplicate is asserted.</returns>
    [Fact]
    public async Task OccurrenceStore_TryRecord_ShouldReturnTrueThenFalseForDuplicateKey()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                await SqliteRecurringOccurrenceSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = new SqliteRecurringOccurrenceStore(factory, options);
                var occurrence = CreateOccurrence("loop-duplicate", null, "key-duplicate-1");

                (await store.TryRecordAsync(occurrence, CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();
                (await store.TryRecordAsync(occurrence, CancellationToken.None).ConfigureAwait(false)).Should().BeFalse();
            }
        }
    }

    /// <summary>
    ///     Verifies that reading the last occurrence for an unknown loop returns no occurrence.
    /// </summary>
    /// <returns>A task that completes after the missing occurrence is asserted.</returns>
    [Fact]
    public async Task OccurrenceStore_GetLast_ShouldReturnNullWhenMissing()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                await SqliteRecurringOccurrenceSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = new SqliteRecurringOccurrenceStore(factory, options);

                var missing = await store.GetLastAsync("unknown-loop", null, CancellationToken.None).ConfigureAwait(false);

                missing.Should().BeNull();
            }
        }
    }

    /// <summary>
    ///     Verifies that reading the last occurrence with an invalid loop name fails.
    /// </summary>
    /// <param name="loopName">The invalid loop name.</param>
    /// <returns>A task that completes after the guard is asserted.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task OccurrenceStore_GetLast_ShouldThrowWhenLoopNameIsInvalid(string? loopName)
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                await SqliteRecurringOccurrenceSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = new SqliteRecurringOccurrenceStore(factory, options);

                Func<Task> act = async () => await store.GetLastAsync(loopName!, null, CancellationToken.None).ConfigureAwait(false);

                await act.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that occurrences for different tenants do not leak across tenant reads.
    /// </summary>
    /// <returns>A task that completes after tenant isolation is asserted.</returns>
    [Fact]
    public async Task OccurrenceStore_GetLast_ShouldIsolateTenants()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                await SqliteRecurringOccurrenceSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = new SqliteRecurringOccurrenceStore(factory, options);
                var now = DateTimeOffset.UtcNow;

                (await store.TryRecordAsync(new RecurringOccurrence("loop-tenant", null, "key-tenant-null", now, now), CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();
                (await store.TryRecordAsync(new RecurringOccurrence("loop-tenant", "tenant-a", "key-tenant-a", now, now), CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();

                var unscoped = await store.GetLastAsync("loop-tenant", null, CancellationToken.None).ConfigureAwait(false);
                var tenantA = await store.GetLastAsync("loop-tenant", "tenant-a", CancellationToken.None).ConfigureAwait(false);
                var tenantB = await store.GetLastAsync("loop-tenant", "tenant-b", CancellationToken.None).ConfigureAwait(false);

                unscoped.Should().NotBeNull();
                unscoped!.OccurrenceKey.Should().Be("key-tenant-null");
                tenantA.Should().NotBeNull();
                tenantA!.OccurrenceKey.Should().Be("key-tenant-a");
                tenantB.Should().BeNull();
            }
        }
    }

    /// <summary>
    ///     Verifies that reading the last occurrence returns the most recently scheduled occurrence.
    /// </summary>
    /// <returns>A task that completes after the most recent occurrence is asserted.</returns>
    [Fact]
    public async Task OccurrenceStore_GetLast_ShouldReturnMostRecentByScheduledAt()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                await SqliteRecurringOccurrenceSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = new SqliteRecurringOccurrenceStore(factory, options);
                var baseTime = DateTimeOffset.UtcNow;

                (await store.TryRecordAsync(new RecurringOccurrence("loop-order", null, "key-order-1", baseTime, baseTime), CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();
                (await store.TryRecordAsync(new RecurringOccurrence("loop-order", null, "key-order-2", baseTime.AddMinutes(5), baseTime.AddMinutes(5)), CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();

                var last = await store.GetLastAsync("loop-order", null, CancellationToken.None).ConfigureAwait(false);

                last.Should().NotBeNull();
                last!.OccurrenceKey.Should().Be("key-order-2");
                last.ScheduledAt.Should().Be(baseTime.AddMinutes(5));
            }
        }
    }

    /// <summary>
    ///     Verifies that an occurrence store with a custom table name round-trips through that table.
    /// </summary>
    /// <returns>A task that completes after the custom table round-trip is asserted.</returns>
    [Fact]
    public async Task OccurrenceStore_WithCustomTableName_ShouldRoundTrip()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions { OccurrenceTableName = "custom_occurrences_roundtrip" };
                await SqliteRecurringOccurrenceSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = new SqliteRecurringOccurrenceStore(factory, options);
                var occurrence = CreateOccurrence("loop-custom", "tenant-a", "key-custom-1");

                (await store.TryRecordAsync(occurrence, CancellationToken.None).ConfigureAwait(false)).Should().BeTrue();

                var last = await store.GetLastAsync("loop-custom", "tenant-a", CancellationToken.None).ConfigureAwait(false);

                last.Should().NotBeNull();
                last!.OccurrenceKey.Should().Be("key-custom-1");
                last.TenantId.Should().Be("tenant-a");
            }
        }
    }

    /// <summary>
    ///     Verifies that recording with an already cancelled token throws.
    /// </summary>
    /// <returns>A task that completes after the cancellation is asserted.</returns>
    [Fact]
    public async Task OccurrenceStore_TryRecord_WithCancelledToken_ShouldThrow()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                await SqliteRecurringOccurrenceSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = new SqliteRecurringOccurrenceStore(factory, options);
                using var cancelled = new CancellationTokenSource();
                cancelled.Cancel();

                Func<Task> act = async () => await store.TryRecordAsync(CreateOccurrence("loop-cancel", null, "key-cancel"), cancelled.Token).ConfigureAwait(false);

                await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the lease schema constants identify the component and version.
    /// </summary>
    /// <returns>A task that completes after the constants are asserted.</returns>
    [Fact]
    public async Task LeaseSchema_Constants_ShouldIdentifyComponentAndVersion()
    {
        SqliteRecurringLeaseSchema.CurrentSchemaVersion.Should().Be(1);
        SqliteRecurringLeaseSchema.ComponentName.Should().Be(SqliteSchemaComponents.RecurringLeases);
        SqliteRecurringLeaseSchema.ComponentName.Should().Be("recurring-leases");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the lease SQL paths point below the package SQL folder.
    /// </summary>
    /// <returns>A task that completes after the paths are asserted.</returns>
    [Fact]
    public async Task LeaseSchema_SqlPaths_ShouldPointBelowPackageSqlFolder()
    {
        const string root = "src/LiteBus.Commands.Recurring.Storage.Sqlite/Sql/";

        SqliteRecurringLeaseSchemaSqlPaths.V1Create.Should().Be(root + "recurring/v1/create.sql");
        SqliteRecurringLeaseSchemaSqlPaths.V1EnsureIndexes.Should().Be(root + "recurring/v1/ensure_indexes.sql");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the lease SQL files describe the create and index scripts.
    /// </summary>
    /// <returns>A task that completes after the SQL files are asserted.</returns>
    [Fact]
    public async Task LeaseSchema_SqlFiles_ShouldDescribeCreateAndIndexScripts()
    {
        var files = SqliteRecurringLeaseSchema.SqlFiles;

        files.Should().HaveCount(2);
        files.Should().Contain(file => file.RelativePath == SqliteRecurringLeaseSchemaSqlPaths.V1Create);
        files.Should().Contain(file => file.RelativePath == SqliteRecurringLeaseSchemaSqlPaths.V1EnsureIndexes);
        files.Should().OnlyContain(file => !string.IsNullOrWhiteSpace(file.Purpose));

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the default lease create script contains the default table name.
    /// </summary>
    /// <returns>A task that completes after the script is asserted.</returns>
    [Fact]
    public async Task LeaseSchema_GetCreateScript_ShouldContainDefaultTableName()
    {
        var script = SqliteRecurringLeaseSchema.GetCreateScript();

        script.Should().Contain("litebus_recurring_leases");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the lease create script renders a custom table name.
    /// </summary>
    /// <returns>A task that completes after the custom script is asserted.</returns>
    [Fact]
    public async Task LeaseSchema_GetCreateScript_ShouldContainCustomTableName()
    {
        var options = new SqliteRecurringLeaseOptions { TableName = "custom_lease_script_table" };

        var script = SqliteRecurringLeaseSchema.GetCreateScript(options);

        script.Should().Contain("custom_lease_script_table");
        script.Should().NotContain("litebus_recurring_leases");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that ensuring the lease schema without a factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task LeaseSchema_Ensure_ShouldThrowWhenFactoryIsNull()
    {
        Func<Task> act = () => SqliteRecurringLeaseSchema.EnsureAsync(null!);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating the lease schema without a factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task LeaseSchema_Validate_ShouldThrowWhenFactoryIsNull()
    {
        Func<Task> act = () => SqliteRecurringLeaseSchema.ValidateAsync(null!);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating the lease schema before ensuring throws a drift error.
    /// </summary>
    /// <returns>A task that completes after the drift error is asserted.</returns>
    [Fact]
    public async Task LeaseSchema_ValidateWithoutEnsure_ShouldThrowDrift()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                Func<Task> act = () => SqliteRecurringLeaseSchema.ValidateAsync(factory, options);

                await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that ensuring then validating the lease schema succeeds.
    /// </summary>
    /// <returns>A task that completes after the validated schema is asserted.</returns>
    [Fact]
    public async Task LeaseSchema_EnsureThenValidate_ShouldSucceed()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();

                await SqliteRecurringLeaseSchema.EnsureAsync(factory, options).ConfigureAwait(false);

                Func<Task> validate = () => SqliteRecurringLeaseSchema.ValidateAsync(factory, options);
                await validate.Should().NotThrowAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the occurrence schema constants identify the component and version.
    /// </summary>
    /// <returns>A task that completes after the constants are asserted.</returns>
    [Fact]
    public async Task OccurrenceSchema_Constants_ShouldIdentifyComponentAndVersion()
    {
        SqliteRecurringOccurrenceSchema.CurrentSchemaVersion.Should().Be(1);
        SqliteRecurringOccurrenceSchema.ComponentName.Should().Be(SqliteSchemaComponents.RecurringOccurrences);
        SqliteRecurringOccurrenceSchema.ComponentName.Should().Be("recurring-occurrences");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the occurrence SQL paths point below the package SQL folder.
    /// </summary>
    /// <returns>A task that completes after the paths are asserted.</returns>
    [Fact]
    public async Task OccurrenceSchema_SqlPaths_ShouldPointBelowPackageSqlFolder()
    {
        const string root = "src/LiteBus.Commands.Recurring.Storage.Sqlite/Sql/";

        SqliteRecurringOccurrenceSchemaSqlPaths.V1Create.Should().Be(root + "recurring/v1/occurrences_create.sql");
        SqliteRecurringOccurrenceSchemaSqlPaths.V1EnsureIndexes.Should().Be(root + "recurring/v1/occurrences_ensure_indexes.sql");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the occurrence SQL files describe the create and index scripts.
    /// </summary>
    /// <returns>A task that completes after the SQL files are asserted.</returns>
    [Fact]
    public async Task OccurrenceSchema_SqlFiles_ShouldDescribeCreateAndIndexScripts()
    {
        var files = SqliteRecurringOccurrenceSchema.SqlFiles;

        files.Should().HaveCount(2);
        files.Should().Contain(file => file.RelativePath == SqliteRecurringOccurrenceSchemaSqlPaths.V1Create);
        files.Should().Contain(file => file.RelativePath == SqliteRecurringOccurrenceSchemaSqlPaths.V1EnsureIndexes);
        files.Should().OnlyContain(file => !string.IsNullOrWhiteSpace(file.Purpose));

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the occurrence create script renders default and custom table names.
    /// </summary>
    /// <returns>A task that completes after both scripts are asserted.</returns>
    [Fact]
    public async Task OccurrenceSchema_GetCreateScript_ShouldRenderTableNames()
    {
        var defaultScript = SqliteRecurringOccurrenceSchema.GetCreateScript();
        var customScript = SqliteRecurringOccurrenceSchema.GetCreateScript(new SqliteRecurringLeaseOptions { OccurrenceTableName = "custom_occurrence_script_table" });

        defaultScript.Should().Contain("litebus_recurring_occurrences");
        customScript.Should().Contain("custom_occurrence_script_table");
        customScript.Should().NotContain("litebus_recurring_occurrences");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that ensuring the occurrence schema without a factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task OccurrenceSchema_Ensure_ShouldThrowWhenFactoryIsNull()
    {
        Func<Task> act = () => SqliteRecurringOccurrenceSchema.EnsureAsync(null!);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating the occurrence schema without a factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task OccurrenceSchema_Validate_ShouldThrowWhenFactoryIsNull()
    {
        Func<Task> act = () => SqliteRecurringOccurrenceSchema.ValidateAsync(null!);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating the occurrence schema before ensuring throws a drift error.
    /// </summary>
    /// <returns>A task that completes after the drift error is asserted.</returns>
    [Fact]
    public async Task OccurrenceSchema_ValidateWithoutEnsure_ShouldThrowDrift()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                Func<Task> act = () => SqliteRecurringOccurrenceSchema.ValidateAsync(factory, options);

                await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that ensuring then validating the occurrence schema succeeds.
    /// </summary>
    /// <returns>A task that completes after the validated schema is asserted.</returns>
    [Fact]
    public async Task OccurrenceSchema_EnsureThenValidate_ShouldSucceed()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();

                await SqliteRecurringOccurrenceSchema.EnsureAsync(factory, options).ConfigureAwait(false);

                Func<Task> validate = () => SqliteRecurringOccurrenceSchema.ValidateAsync(factory, options);
                await validate.Should().NotThrowAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the lease and occurrence schemas track different components.
    /// </summary>
    /// <returns>A task that completes after the component difference is asserted.</returns>
    [Fact]
    public async Task Schemas_LeaseAndOccurrenceComponents_ShouldDiffer()
    {
        SqliteRecurringLeaseSchema.ComponentName.Should().NotBe(SqliteRecurringOccurrenceSchema.ComponentName);
        SqliteRecurringLeaseSchema.CurrentSchemaVersion.Should().Be(SqliteRecurringOccurrenceSchema.CurrentSchemaVersion);

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that creating a lease diagnostic check without a registration fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task LeaseDiagnostic_Constructor_ShouldThrowWhenRegistrationIsNull()
    {
        var act = () => new SqliteRecurringLeaseSchemaDiagnosticCheck(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the lease diagnostic check name matches its stable probe name.
    /// </summary>
    /// <returns>A task that completes after the name is asserted.</returns>
    [Fact]
    public async Task LeaseDiagnostic_Name_ShouldMatchCheckName()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var check = new SqliteRecurringLeaseSchemaDiagnosticCheck(new SqliteRecurringLeaseRegistration(factory, new SqliteRecurringLeaseOptions()));

                SqliteRecurringLeaseSchemaDiagnosticCheck.CheckName.Should().Be("commands.recurring.sqlite.schema");
                check.Name.Should().Be(SqliteRecurringLeaseSchemaDiagnosticCheck.CheckName);
            }
        }
    }

    /// <summary>
    ///     Verifies that the lease diagnostic check reports healthy after the schema is ensured.
    /// </summary>
    /// <returns>A task that completes after the healthy result is asserted.</returns>
    [Fact]
    public async Task LeaseDiagnostic_CheckAsync_ShouldReportHealthyAfterEnsure()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                await SqliteRecurringLeaseSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var check = new SqliteRecurringLeaseSchemaDiagnosticCheck(new SqliteRecurringLeaseRegistration(factory, options));

                var result = await check.CheckAsync().ConfigureAwait(false);

                result.Status.Should().Be(DiagnosticStatus.Healthy);
                result.Data.Should().NotBeNull();
                result.Data!["component"].Should().Be(SqliteRecurringLeaseSchema.ComponentName);
                result.Data!["expectedVersion"].Should().Be(SqliteRecurringLeaseSchema.CurrentSchemaVersion);
                result.Data!["tableName"].Should().Be(options.TableName);
            }
        }
    }

    /// <summary>
    ///     Verifies that the lease diagnostic check reports unhealthy before the schema is ensured.
    /// </summary>
    /// <returns>A task that completes after the unhealthy result is asserted.</returns>
    [Fact]
    public async Task LeaseDiagnostic_CheckAsync_ShouldReportUnhealthyWithoutSchema()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                var check = new SqliteRecurringLeaseSchemaDiagnosticCheck(new SqliteRecurringLeaseRegistration(factory, options));

                var result = await check.CheckAsync().ConfigureAwait(false);

                result.Status.Should().Be(DiagnosticStatus.Unhealthy);
                result.Data.Should().NotBeNull();
                result.Data!["actualVersion"].Should().Be(0);
                result.Data!["tableName"].Should().Be(options.TableName);
            }
        }
    }

    /// <summary>
    ///     Verifies that creating an occurrence diagnostic check without a registration fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task OccurrenceDiagnostic_Constructor_ShouldThrowWhenRegistrationIsNull()
    {
        var act = () => new SqliteRecurringOccurrenceSchemaDiagnosticCheck(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the occurrence diagnostic check name matches its stable probe name.
    /// </summary>
    /// <returns>A task that completes after the name is asserted.</returns>
    [Fact]
    public async Task OccurrenceDiagnostic_Name_ShouldMatchCheckName()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var check = new SqliteRecurringOccurrenceSchemaDiagnosticCheck(new SqliteRecurringLeaseRegistration(factory, new SqliteRecurringLeaseOptions()));

                SqliteRecurringOccurrenceSchemaDiagnosticCheck.CheckName.Should().Be("commands.recurring.sqlite.occurrences");
                check.Name.Should().Be(SqliteRecurringOccurrenceSchemaDiagnosticCheck.CheckName);
            }
        }
    }

    /// <summary>
    ///     Verifies that the occurrence diagnostic check reports healthy after the schema is ensured.
    /// </summary>
    /// <returns>A task that completes after the healthy result is asserted.</returns>
    [Fact]
    public async Task OccurrenceDiagnostic_CheckAsync_ShouldReportHealthyAfterEnsure()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                await SqliteRecurringOccurrenceSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var check = new SqliteRecurringOccurrenceSchemaDiagnosticCheck(new SqliteRecurringLeaseRegistration(factory, options));

                var result = await check.CheckAsync().ConfigureAwait(false);

                result.Status.Should().Be(DiagnosticStatus.Healthy);
                result.Data.Should().NotBeNull();
                result.Data!["component"].Should().Be(SqliteRecurringOccurrenceSchema.ComponentName);
                result.Data!["expectedVersion"].Should().Be(SqliteRecurringOccurrenceSchema.CurrentSchemaVersion);
                result.Data!["tableName"].Should().Be(options.OccurrenceTableName);
            }
        }
    }

    /// <summary>
    ///     Verifies that the occurrence diagnostic check reports unhealthy before the schema is ensured.
    /// </summary>
    /// <returns>A task that completes after the unhealthy result is asserted.</returns>
    [Fact]
    public async Task OccurrenceDiagnostic_CheckAsync_ShouldReportUnhealthyWithoutSchema()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions();
                var check = new SqliteRecurringOccurrenceSchemaDiagnosticCheck(new SqliteRecurringLeaseRegistration(factory, options));

                var result = await check.CheckAsync().ConfigureAwait(false);

                result.Status.Should().Be(DiagnosticStatus.Unhealthy);
                result.Data.Should().NotBeNull();
                result.Data!["actualVersion"].Should().Be(0);
                result.Data!["tableName"].Should().Be(options.OccurrenceTableName);
            }
        }
    }

    /// <summary>
    ///     Verifies that creating a lease schema initializer without a registration fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task LeaseInitializer_Constructor_ShouldThrowWhenRegistrationIsNull()
    {
        var act = () => new SqliteRecurringLeaseSchemaInitializer(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the lease initializer ensures the schema when creation is enabled.
    /// </summary>
    /// <returns>A task that completes after the ensured schema is asserted.</returns>
    [Fact]
    public async Task LeaseInitializer_RunAsync_ShouldEnsureSchemaWhenEnabled()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions { ValidateSchemaCreationOnStartup = true };
                var initializer = new SqliteRecurringLeaseSchemaInitializer(new SqliteRecurringLeaseRegistration(factory, options));

                await initializer.RunAsync(CancellationToken.None).ConfigureAwait(false);

                Func<Task> validate = () => SqliteRecurringLeaseSchema.ValidateAsync(factory, options);
                await validate.Should().NotThrowAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the lease initializer does nothing when both startup flags are disabled.
    /// </summary>
    /// <returns>A task that completes after the skipped initialization is asserted.</returns>
    [Fact]
    public async Task LeaseInitializer_RunAsync_ShouldDoNothingWhenDisabled()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions
                {
                    EnsureSchemaCreationOnStartup = false,
                    ValidateSchemaCreationOnStartup = false
                };
                var initializer = new SqliteRecurringLeaseSchemaInitializer(new SqliteRecurringLeaseRegistration(factory, options));

                Func<Task> run = () => initializer.RunAsync(CancellationToken.None);
                await run.Should().NotThrowAsync().ConfigureAwait(false);

                Func<Task> validate = () => SqliteRecurringLeaseSchema.ValidateAsync(factory, options);
                await validate.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the lease initializer throws when validation is enabled but the schema is missing.
    /// </summary>
    /// <returns>A task that completes after the validation failure is asserted.</returns>
    [Fact]
    public async Task LeaseInitializer_RunAsync_ShouldThrowWhenValidateEnabledWithoutSchema()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions
                {
                    EnsureSchemaCreationOnStartup = false,
                    ValidateSchemaCreationOnStartup = true
                };
                var initializer = new SqliteRecurringLeaseSchemaInitializer(new SqliteRecurringLeaseRegistration(factory, options));

                Func<Task> act = () => initializer.RunAsync(CancellationToken.None);

                await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that creating an occurrence schema initializer without a registration fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task OccurrenceInitializer_Constructor_ShouldThrowWhenRegistrationIsNull()
    {
        var act = () => new SqliteRecurringOccurrenceSchemaInitializer(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the occurrence initializer ensures the schema when creation is enabled.
    /// </summary>
    /// <returns>A task that completes after the ensured schema is asserted.</returns>
    [Fact]
    public async Task OccurrenceInitializer_RunAsync_ShouldEnsureSchemaWhenEnabled()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions { ValidateSchemaCreationOnStartup = true };
                var initializer = new SqliteRecurringOccurrenceSchemaInitializer(new SqliteRecurringLeaseRegistration(factory, options));

                await initializer.RunAsync(CancellationToken.None).ConfigureAwait(false);

                Func<Task> validate = () => SqliteRecurringOccurrenceSchema.ValidateAsync(factory, options);
                await validate.Should().NotThrowAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the occurrence initializer does nothing when both startup flags are disabled.
    /// </summary>
    /// <returns>A task that completes after the skipped initialization is asserted.</returns>
    [Fact]
    public async Task OccurrenceInitializer_RunAsync_ShouldDoNothingWhenDisabled()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteRecurringLeaseOptions
                {
                    EnsureSchemaCreationOnStartup = false,
                    ValidateSchemaCreationOnStartup = false
                };
                var initializer = new SqliteRecurringOccurrenceSchemaInitializer(new SqliteRecurringLeaseRegistration(factory, options));

                Func<Task> run = () => initializer.RunAsync(CancellationToken.None);
                await run.Should().NotThrowAsync().ConfigureAwait(false);

                Func<Task> validate = () => SqliteRecurringOccurrenceSchema.ValidateAsync(factory, options);
                await validate.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that composing the lease module without a connection fails with a storage configuration error.
    /// </summary>
    /// <returns>A task that completes after the missing connection is reported.</returns>
    [Fact]
    public async Task Composition_WithoutConnection_ShouldThrowStorageConfigurationError()
    {
        var services = new ServiceCollection();
        var act = () => services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddCommands(commands => commands.UseSqliteRecurringLease(sqlite =>
            {
                sqlite.UseOptions(new SqliteRecurringLeaseOptions());
                sqlite.DisableSchemaInitialization();
            }));
        });

        act.Should().Throw<DurableStorageConfigurationException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that composing the lease module with invalid options fails validation.
    /// </summary>
    /// <returns>A task that completes after the invalid options are reported.</returns>
    [Fact]
    public async Task Composition_WithInvalidOptions_ShouldThrowOutOfRange()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var services = new ServiceCollection();
            var act = () => services.AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddCommands(commands => commands.UseSqliteRecurringLease(sqlite =>
                {
                    sqlite.UseConnectionString(database.ConnectionString);
                    sqlite.UseOptions(new SqliteRecurringLeaseOptions { LeaseDuration = TimeSpan.Zero });
                }));
            });

            act.Should().Throw<ArgumentOutOfRangeException>();
        }
    }

    /// <summary>
    ///     Verifies that composing the lease module with a connection string resolves the lease and occurrence store.
    /// </summary>
    /// <returns>A task that completes after the resolved services are asserted.</returns>
    [Fact]
    public async Task Composition_WithConnectionString_ShouldResolveLeaseAndStore()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var options = new SqliteRecurringLeaseOptions { TableName = "composed_recurring_leases" };
            var services = new ServiceCollection();
            services.AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddCommands(commands => commands.UseSqliteRecurringLease(sqlite =>
                {
                    sqlite.UseConnectionString(database.ConnectionString);
                    sqlite.UseOptions(options);
                    sqlite.DisableSchemaInitialization();
                }));
            });
            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();

            var lease = scope.ServiceProvider.GetRequiredService<IRecurringCommandLease>();
            var store = scope.ServiceProvider.GetRequiredService<IRecurringOccurrenceStore>();
            var registration = scope.ServiceProvider.GetRequiredService<SqliteRecurringLeaseRegistration>();

            lease.Should().BeOfType<SqliteRecurringCommandLease>();
            store.Should().BeOfType<SqliteRecurringOccurrenceStore>();
            registration.Options.TableName.Should().Be("composed_recurring_leases");
        }
    }

    /// <summary>
    ///     Verifies that resolving the lease without a configured factory reports a missing dependency.
    /// </summary>
    /// <returns>A task that completes after the missing dependency is asserted.</returns>
    [Fact]
    public async Task Composition_WithoutFactory_ResolvingLease_ShouldThrowMissingDependency()
    {
        var services = new ServiceCollection();
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddCommands(commands => commands.UseSqliteRecurringLease());
        });
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var act = () => scope.ServiceProvider.GetRequiredService<IRecurringCommandLease>();

        act.Should().Throw<LiteBusDependencyResolutionException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Creates a recurring occurrence with the current timestamps for store tests.
    /// </summary>
    /// <param name="loopName">The recurring loop name.</param>
    /// <param name="tenantId">The tenant identifier, or <see langword="null" /> for unscoped loops.</param>
    /// <param name="occurrenceKey">The stable occurrence key.</param>
    /// <returns>The occurrence to record.</returns>
    private static RecurringOccurrence CreateOccurrence(string loopName, string? tenantId, string occurrenceKey)
    {
        var now = DateTimeOffset.UtcNow;
        return new RecurringOccurrence(loopName, tenantId, occurrenceKey, now, now);
    }

    /// <summary>
    ///     Reads the persisted expiry ticks for one lease.
    /// </summary>
    /// <param name="database">The temporary database.</param>
    /// <param name="tableName">The lease table name.</param>
    /// <param name="leaseName">The lease row name.</param>
    /// <returns>The persisted UTC tick deadline.</returns>
    private static async Task<long> ReadExpiryAsync(SqliteTestDatabase database, string tableName, string leaseName)
    {
        var result = await database.ExecuteScalarAsync(
            $"SELECT expires_at FROM {SqliteIdentifier.Quote(tableName)} WHERE lease_name = '{leaseName}';").ConfigureAwait(false);
        result.Should().NotBeNull();
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Counts rows in the lease table through an independent connection.
    /// </summary>
    /// <param name="database">The temporary database.</param>
    /// <param name="tableName">The lease table name.</param>
    /// <returns>The number of persisted lease rows.</returns>
    private static async Task<long> CountRowsAsync(SqliteTestDatabase database, string tableName)
    {
        var result = await database.ExecuteScalarAsync($"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(tableName)};").ConfigureAwait(false);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Polls a persistence condition until it becomes true or the bounded timeout expires.
    /// </summary>
    /// <param name="condition">The asynchronous condition to observe.</param>
    /// <param name="timeout">The maximum time to wait for the condition.</param>
    /// <returns>A task that completes when the condition is observed.</returns>
    private static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout)
    {
        using var cancellation = new CancellationTokenSource(timeout);
        while (!await condition().ConfigureAwait(false))
        {
            cancellation.Token.ThrowIfCancellationRequested();
            await Task.Delay(TimeSpan.FromMilliseconds(10), cancellation.Token).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Records dependency registrations and host entries for module composition assertions.
    /// </summary>
    private sealed class FakeDependencyRegistry : IDependencyRegistry
    {
        /// <summary>
        ///     The descriptors registered through the fake registry.
        /// </summary>
        private readonly List<DependencyDescriptor> _descriptors = [];

        /// <inheritdoc />
        public int Count => _descriptors.Count;

        /// <inheritdoc />
        public void Register(DependencyDescriptor descriptor)
        {
            _descriptors.Add(descriptor);
        }

        /// <inheritdoc />
        public void Replace(DependencyDescriptor descriptor)
        {
            _descriptors.RemoveAll(existing => existing.DependencyType == descriptor.DependencyType);
            _descriptors.Add(descriptor);
        }

        /// <inheritdoc />
        public void RegisterCollection(DependencyDescriptor descriptor)
        {
            _descriptors.Add(descriptor);
        }

        /// <inheritdoc />
        public IEnumerator<DependencyDescriptor> GetEnumerator()
        {
            return _descriptors.GetEnumerator();
        }

        /// <inheritdoc />
        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    /// <summary>
    ///     Records module configuration entries for module composition assertions.
    /// </summary>
    private sealed class FakeModuleConfiguration : IModuleConfiguration
    {
        /// <summary>
        ///     The context objects stored by type.
        /// </summary>
        private readonly Dictionary<Type, object> _contexts = new();

        /// <summary>
        ///     The startup task types registered through the fake configuration.
        /// </summary>
        private readonly List<Type> _startupTasks = [];

        /// <summary>
        ///     The background service types registered through the fake configuration.
        /// </summary>
        private readonly List<Type> _backgroundServices = [];

        /// <summary>
        ///     The diagnostic probe descriptors registered through the fake configuration.
        /// </summary>
        private readonly List<DiagnosticCheckDescriptor> _diagnosticChecks = [];

        /// <summary>
        ///     The composition validations registered through the fake configuration.
        /// </summary>
        private readonly List<Action> _compositionValidations = [];

        /// <inheritdoc />
        public IDependencyRegistry DependencyRegistry { get; } = new FakeDependencyRegistry();

        /// <inheritdoc />
        public IReadOnlyList<Type> StartupTasks => _startupTasks;

        /// <inheritdoc />
        public IReadOnlyList<Type> BackgroundServices => _backgroundServices;

        /// <inheritdoc />
        public IReadOnlyList<DiagnosticCheckDescriptor> DiagnosticChecks => _diagnosticChecks;

        /// <inheritdoc />
        public IReadOnlyList<Action> CompositionValidations => _compositionValidations;

        /// <inheritdoc />
        public void RegisterStartupTask(Type implementationType)
        {
            _startupTasks.Add(implementationType);
        }

        /// <inheritdoc />
        public void RegisterBackgroundService(Type implementationType)
        {
            _backgroundServices.Add(implementationType);
        }

        /// <inheritdoc />
        public void RegisterDiagnosticCheck(Type implementationType, string name)
        {
            _diagnosticChecks.Add(new DiagnosticCheckDescriptor(implementationType, name));
        }

        /// <inheritdoc />
        public void RegisterCompositionValidation(Action validate)
        {
            _compositionValidations.Add(validate);
        }

        /// <inheritdoc />
        public T GetContext<T>()
            where T : class
        {
            return (T) _contexts[typeof(T)];
        }

        /// <inheritdoc />
        public void SetContext<T>(T context)
            where T : class
        {
            _contexts[typeof(T)] = context;
        }

        /// <inheritdoc />
        public bool TryGetContext<T>(out T? context)
            where T : class
        {
            if (_contexts.TryGetValue(typeof(T), out var stored))
            {
                context = (T) stored;
                return true;
            }

            context = null;
            return false;
        }

        /// <inheritdoc />
        public T GetOrCreateContext<T>(Func<T> factory)
            where T : class
        {
            if (_contexts.TryGetValue(typeof(T), out var stored))
            {
                return (T) stored;
            }

            var created = factory();
            _contexts[typeof(T)] = created;
            return created;
        }
    }
}
