using LiteBus.Auditing;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Storage.Sqlite;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.IntegrationTests.Sqlite.Commands;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Auditing;

/// <summary>
///     Verifies SQLite audit store options, builders, schema, mappers, chain store edge cases, and trail write gates.
/// </summary>
public sealed class SqliteAuditingOptionsAndEdgeTests
{
    /// <summary>
    ///     Gets the UTC-second baseline used for deterministic audit timestamps.
    /// </summary>
    private static readonly DateTimeOffset BaseTime = DateTimeOffset.FromUnixTimeSeconds(
        DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    /// <summary>
    ///     Verifies that default store options expose the expected table names and startup flags.
    /// </summary>
    /// <returns>A task that completes after the defaults are asserted.</returns>
    [Fact]
    public async Task Options_Defaults_ShouldExposeExpectedTableNamesAndStartupFlags()
    {
        var options = new SqliteAuditStoreOptions();

        options.TableName.Should().Be("litebus_audit_records");
        options.HeadsTableName.Should().Be("litebus_audit_heads");
        options.CheckpointsTableName.Should().Be("litebus_audit_checkpoints");
        options.EnsureSchemaCreationOnStartup.Should().BeTrue();
        options.ValidateSchemaCreationOnStartup.Should().BeTrue();
        options.EnableAppendOnlyTriggers.Should().BeFalse();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating default options succeeds.
    /// </summary>
    /// <returns>A task that completes after validation succeeds.</returns>
    [Fact]
    public async Task Options_Validate_ShouldAcceptDefaults()
    {
        var options = new SqliteAuditStoreOptions();
        var act = () => options.Validate();

        act.Should().NotThrow();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating a blank records table name fails.
    /// </summary>
    /// <param name="tableName">The invalid table name.</param>
    /// <returns>A task that completes after the validation failure is asserted.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Options_Validate_ShouldRejectInvalidTableName(string? tableName)
    {
        var options = new SqliteAuditStoreOptions { TableName = tableName! };
        var act = () => options.Validate();

        act.Should().Throw<ArgumentException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating a blank heads table name fails.
    /// </summary>
    /// <param name="tableName">The invalid heads table name.</param>
    /// <returns>A task that completes after the validation failure is asserted.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Options_Validate_ShouldRejectInvalidHeadsTableName(string? tableName)
    {
        var options = new SqliteAuditStoreOptions { HeadsTableName = tableName! };
        var act = () => options.Validate();

        act.Should().Throw<ArgumentException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating a blank checkpoints table name fails.
    /// </summary>
    /// <param name="tableName">The invalid checkpoints table name.</param>
    /// <returns>A task that completes after the validation failure is asserted.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Options_Validate_ShouldRejectInvalidCheckpointsTableName(string? tableName)
    {
        var options = new SqliteAuditStoreOptions { CheckpointsTableName = tableName! };
        var act = () => options.Validate();

        act.Should().Throw<ArgumentException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating a blank metadata table name fails.
    /// </summary>
    /// <param name="tableName">The invalid metadata table name.</param>
    /// <returns>A task that completes after the validation failure is asserted.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Options_Validate_ShouldRejectInvalidMetadataTableName(string? tableName)
    {
        var options = new SqliteAuditStoreOptions { MetadataTableName = tableName! };
        var act = () => options.Validate();

        act.Should().Throw<ArgumentException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that record copy expressions preserve table names while toggling flags.
    /// </summary>
    /// <returns>A task that completes after the copied options are asserted.</returns>
    [Fact]
    public async Task Options_WithExpressions_ShouldPreserveTableNamesWhileTogglingFlags()
    {
        var options = new SqliteAuditStoreOptions { TableName = "audit_records" };

        var enabled = options with
        {
            EnableAppendOnlyTriggers = true,
            EnsureSchemaCreationOnStartup = false,
            ValidateSchemaCreationOnStartup = false
        };

        enabled.TableName.Should().Be("audit_records");
        enabled.EnableAppendOnlyTriggers.Should().BeTrue();
        enabled.EnsureSchemaCreationOnStartup.Should().BeFalse();
        enabled.ValidateSchemaCreationOnStartup.Should().BeFalse();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that using a null connection factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Builder_UseConnectionFactory_ShouldThrowWhenFactoryIsNull()
    {
        var builder = new SqliteAuditModuleBuilder();
        var act = () => builder.UseConnectionFactory(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that using a null connection string fails.
    /// </summary>
    /// <param name="connectionString">The invalid connection string.</param>
    /// <returns>A task that completes after the guard is asserted.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Builder_UseConnectionString_ShouldThrowWhenNullOrWhitespace(string? connectionString)
    {
        var builder = new SqliteAuditModuleBuilder();
        var act = () => builder.UseConnectionString(connectionString!);

        act.Should().Throw<ArgumentException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that using a null connection fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Builder_UseConnection_ShouldThrowWhenConnectionIsNull()
    {
        var builder = new SqliteAuditModuleBuilder();
        var act = () => builder.UseConnection(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that using null connection options fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Builder_UseConnectionOptions_ShouldThrowWhenOptionsIsNull()
    {
        var builder = new SqliteAuditModuleBuilder();
        var act = () => builder.UseConnectionOptions(null!);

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
        var builder = new SqliteAuditModuleBuilder();
        var act = () => builder.UseOptions(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that builder connection helpers chain on the same instance.
    /// </summary>
    /// <returns>A task that completes after chaining is asserted.</returns>
    [Fact]
    public async Task Builder_ConnectionHelpers_ShouldChainOnTheSameInstance()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var builder = new SqliteAuditModuleBuilder();

                builder.UseConnectionFactory(factory).Should().BeSameAs(builder);
                builder.UseConnectionString("Data Source=:memory:").Should().BeSameAs(builder);
                builder.UseOptions(new SqliteAuditStoreOptions()).Should().BeSameAs(builder);
                builder.EnableAppendOnlyTriggers(true).Should().BeSameAs(builder);
                builder.EnableAppendOnlyTriggers(false).Should().BeSameAs(builder);
                builder.EnsureSchemaCreationOnStartup().Should().BeSameAs(builder);
                builder.DisableSchemaInitialization().Should().BeSameAs(builder);
            }
        }
    }

    /// <summary>
    ///     Verifies that wrapping a caller-owned connection chains on the same builder.
    /// </summary>
    /// <returns>A task that completes after the connection overloads are asserted.</returns>
    [Fact]
    public async Task Builder_UseConnectionOverloads_ShouldChainOnTheSameInstance()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        var builder = new SqliteAuditModuleBuilder();

        builder.UseConnection(connection).Should().BeSameAs(builder);
        builder.UseConnectionOptions(new SqliteConnectionOptions { ExistingConnection = connection }).Should().BeSameAs(builder);

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that enabling triggers and startup creation updates the copied options.
    /// </summary>
    /// <returns>A task that completes after the option flags are asserted.</returns>
    [Fact]
    public async Task Builder_FlagHelpers_ShouldUpdateCopiedOptions()
    {
        var builder = new SqliteAuditModuleBuilder();

        builder.EnableAppendOnlyTriggers().Options.EnableAppendOnlyTriggers.Should().BeTrue();
        builder.EnsureSchemaCreationOnStartup().Options.EnsureSchemaCreationOnStartup.Should().BeTrue();

        await Task.CompletedTask.ConfigureAwait(false);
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
                var options = new SqliteAuditStoreOptions();
                var registration = new SqliteAuditStoreRegistration(factory, options);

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
        var act = () => new SqliteAuditStoreRegistration(null!, new SqliteAuditStoreOptions());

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
                var act = () => new SqliteAuditStoreRegistration(factory, null!);

                act.Should().Throw<ArgumentNullException>();
            }
        }
    }

    /// <summary>
    ///     Verifies that creating an audit module without a builder action fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Module_ShouldThrowWhenBuilderIsNull()
    {
        var act = () => new SqliteAuditModule(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that building an audit module without configuration fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Module_Build_ShouldThrowWhenConfigurationIsNull()
    {
        var module = new SqliteAuditModule(_ => { });
        var act = () => module.Build(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that composing the audit module without a connection fails with a storage configuration error.
    /// </summary>
    /// <returns>A task that completes after the missing connection is reported.</returns>
    [Fact]
    public async Task Module_BuildWithoutConnection_ShouldThrowStorageConfigurationError()
    {
        var services = new ServiceCollection();
        var act = () =>
        {
            services.AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddAuditing(auditing =>
                {
                    auditing.ForCommands();
                    auditing.UseSqliteStore(sqlite =>
                    {
                        sqlite.UseOptions(new SqliteAuditStoreOptions());
                        sqlite.DisableSchemaInitialization();
                    });
                });
            });

            using var _ = services.BuildServiceProvider();
        };

        act.Should().Throw<DurableStorageConfigurationException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that calling the SQLite store extension without a builder fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task UseSqliteStore_ShouldThrowWhenBuilderIsNull()
    {
        var act = () => ((AuditingModuleBuilder) null!).UseSqliteStore(_ => { });

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that calling the SQLite store extension without configuration fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task UseSqliteStore_ShouldThrowWhenConfigureIsNull()
    {
        var services = new ServiceCollection();
        var act = () =>
        {
            services.AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddAuditing(auditing =>
                {
                    auditing.ForCommands();
                    auditing.UseSqliteStore(null!);
                });
            });

            using var _ = services.BuildServiceProvider();
        };

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that registering the SQLite store twice keeps one registration.
    /// </summary>
    /// <returns>A task that completes after the second registration is ignored.</returns>
    [Fact]
    public async Task UseSqliteStore_CallingTwice_ShouldKeepASingleRegistration()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                var provider = BuildProvider(factory, options, registerTwice: true);
                await using (provider.ConfigureAwait(false))
                {
                    using var scope = provider.CreateScope();
                    var auditingOptions = scope.ServiceProvider.GetRequiredService<AuditingOptions>();

                    auditingOptions.TrailType.Should().Be(typeof(SqliteAuditTrail<>));
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that registering the SQLite store after another store conflicts.
    /// </summary>
    /// <returns>A task that completes after the conflict is reported.</returns>
    [Fact]
    public async Task UseSqliteStore_WhenAnotherStoreIsRegistered_ShouldThrowConflict()
    {
        var services = new ServiceCollection();
        var act = () =>
        {
            services.AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddAuditing(auditing =>
                {
                    auditing.ForCommands();
                    auditing.Options.TrailType = typeof(string);
                    auditing.UseSqliteStore(sqlite => sqlite.UseConnectionString("Data Source=:memory:"));
                });
            });

            using var _ = services.BuildServiceProvider();
        };

        act.Should().Throw<LiteBusConfigurationException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the SQLite store composition closes the trail over the SQLite document.
    /// </summary>
    /// <returns>A task that completes after the composed trail and store are asserted.</returns>
    [Fact]
    public async Task UseSqliteStore_ShouldCloseTrailAndChainStoreOverTheSqliteDocument()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions { TableName = "custom_audit_records" };
                var provider = BuildProvider(factory, options, registerTwice: false);
                await using (provider.ConfigureAwait(false))
                {
                    using var scope = provider.CreateScope();
                    var auditingOptions = scope.ServiceProvider.GetRequiredService<AuditingOptions>();
                    var registration = scope.ServiceProvider.GetRequiredService<SqliteAuditStoreRegistration>();

                    auditingOptions.TrailType.Should().Be(typeof(SqliteAuditTrail<>));
                    auditingOptions.ChainStoreType.Should().Be(typeof(SqliteAuditChainStore<>));
                    registration.Options.TableName.Should().Be("custom_audit_records");
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that mapping a null record fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Mapper_Map_ShouldThrowWhenRecordIsNull()
    {
        var mapper = new SqliteAuditRecordMapper();
        var act = () => mapper.Map(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the mapper copies every scalar, actor, and property field.
    /// </summary>
    /// <returns>A task that completes after the mapped document is asserted.</returns>
    [Fact]
    public async Task Mapper_Map_ShouldCopyEveryField()
    {
        var record = new AuditRecord
        {
            Id = Guid.NewGuid(),
            Action = "orders.place-order",
            Actor = new AuditActor
            {
                Id = "actor-1",
                Kind = AuditActor.UserKind,
                DisplayName = "Actor One",
                OnBehalfOf = "actor-parent"
            },
            Outcome = AuditOutcome.Succeeded,
            OccurredAt = BaseTime,
            Duration = TimeSpan.FromMilliseconds(12),
            Category = "orders",
            TargetKind = "order",
            TargetId = "order-1",
            Reason = "customer-request",
            FailureCode = null,
            MessageType = "PlaceOrder",
            CorrelationId = "correlation-1",
            TenantId = "tenant-a",
            Properties = new Dictionary<string, string>(StringComparer.Ordinal) { ["region"] = "eu" }
        };

        var mapped = new SqliteAuditRecordMapper().Map(record);

        mapped.Id.Should().Be(record.Id);
        mapped.Action.Should().Be("orders.place-order");
        mapped.ActorId.Should().Be("actor-1");
        mapped.ActorKind.Should().Be(AuditActor.UserKind);
        mapped.ActorDisplayName.Should().Be("Actor One");
        mapped.ActorOnBehalfOf.Should().Be("actor-parent");
        mapped.Outcome.Should().Be(AuditOutcome.Succeeded);
        mapped.OccurredAt.Should().Be(BaseTime);
        mapped.Duration.Should().Be(TimeSpan.FromMilliseconds(12));
        mapped.Category.Should().Be("orders");
        mapped.TargetKind.Should().Be("order");
        mapped.TargetId.Should().Be("order-1");
        mapped.Reason.Should().Be("customer-request");
        mapped.MessageType.Should().Be("PlaceOrder");
        mapped.CorrelationId.Should().Be("correlation-1");
        mapped.TenantId.Should().Be("tenant-a");
        mapped.Properties.Should().ContainKey("region");
        mapped.Segment.Should().BeNull();
        mapped.Sequence.Should().Be(0);
        mapped.Hash.Should().BeNull();
        mapped.PreviousHash.Should().BeNull();
        mapped.HashScheme.Should().BeNull();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that a record without an actor maps actor fields to null.
    /// </summary>
    /// <returns>A task that completes after the null actor mapping is asserted.</returns>
    [Fact]
    public async Task Mapper_Map_ShouldMapMissingActorToNulls()
    {
        var record = new AuditRecord
        {
            Id = Guid.NewGuid(),
            Action = "no-actor",
            Outcome = AuditOutcome.Succeeded,
            OccurredAt = BaseTime,
            TenantId = "tenant-a",
            Properties = new Dictionary<string, string>(StringComparer.Ordinal)
        };

        var mapped = new SqliteAuditRecordMapper().Map(record);

        mapped.ActorId.Should().BeNull();
        mapped.ActorKind.Should().BeNull();
        mapped.ActorDisplayName.Should().BeNull();
        mapped.ActorOnBehalfOf.Should().BeNull();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the mapper copies properties with an ordinal comparer.
    /// </summary>
    /// <returns>A task that completes after the comparer is asserted.</returns>
    [Fact]
    public async Task Mapper_Map_ShouldCopyPropertiesWithOrdinalComparer()
    {
        var record = CreateRecord("ordinal-props", AuditOutcome.Succeeded, "tenant-a");

        var mapped = new SqliteAuditRecordMapper().Map(record);

        mapped.Properties.Comparer.Should().BeSameAs(StringComparer.Ordinal);
        mapped.Properties.Should().ContainKey("pii");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that segmenting a null document fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Segmenter_SegmentOf_ShouldThrowWhenDocumentIsNull()
    {
        var segmenter = new SqliteAuditRecordSegmenter();
        var act = () => segmenter.SegmentOf(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the segment combines the category and the year.
    /// </summary>
    /// <returns>A task that completes after the segment key is asserted.</returns>
    [Fact]
    public async Task Segmenter_SegmentOf_ShouldCombineCategoryAndYear()
    {
        var segmenter = new SqliteAuditRecordSegmenter();
        var document = CreateDocument("segmented", "tenant-a", "orders", BaseTime);

        segmenter.SegmentOf(document).Should().Be("orders/" + BaseTime.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/tenant-a");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that a missing category falls back to the uncategorized segment.
    /// </summary>
    /// <param name="category">The missing category value.</param>
    /// <returns>A task that completes after the fallback segment is asserted.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Segmenter_SegmentOf_ShouldUseUncategorizedWhenCategoryIsMissing(string? category)
    {
        var segmenter = new SqliteAuditRecordSegmenter();
        var document = CreateDocument("uncategorized", "tenant-a", category, BaseTime);

        segmenter.SegmentOf(document).Should().Be("uncategorized/" + BaseTime.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/tenant-a");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that creating a genesis document returns null.
    /// </summary>
    /// <returns>A task that completes after the null genesis is asserted.</returns>
    [Fact]
    public async Task Segmenter_CreateGenesis_ShouldReturnNull()
    {
        var segmenter = new SqliteAuditRecordSegmenter();
        var document = CreateDocument("genesis", "tenant-a");

        segmenter.CreateGenesis("orders/2024", document).Should().BeNull();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that describing a segment carries the tenant, category, and year.
    /// </summary>
    /// <returns>A task that completes after the segment description is asserted.</returns>
    [Fact]
    public async Task Segmenter_DescribeSegment_ShouldCarryTenantCategoryAndYear()
    {
        var segmenter = new SqliteAuditRecordSegmenter();
        var document = CreateDocument("described", "tenant-a", "orders", BaseTime);

        var info = segmenter.DescribeSegment("orders/" + BaseTime.Year.ToString(System.Globalization.CultureInfo.InvariantCulture), document);

        info.Key.Should().Be("orders/" + BaseTime.Year.ToString(System.Globalization.CultureInfo.InvariantCulture));
        info.TenantId.Should().Be("tenant-a");
        info.Attributes.Should().ContainKey("category");
        info.Attributes.Should().ContainKey("year");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that segmenter guards reject blank segments and null documents.
    /// </summary>
    /// <returns>A task that completes after the guards are asserted.</returns>
    [Fact]
    public async Task Segmenter_Guards_ShouldRejectBlankSegmentsAndNullDocuments()
    {
        var segmenter = new SqliteAuditRecordSegmenter();
        var document = CreateDocument("guards", "tenant-a");

        var blankGenesis = () => segmenter.CreateGenesis("   ", document);
        var nullGenesis = () => segmenter.CreateGenesis("orders/2024", null!);
        var blankDescribe = () => segmenter.DescribeSegment("", document);
        var nullDescribe = () => segmenter.DescribeSegment("orders/2024", null!);

        blankGenesis.Should().Throw<ArgumentException>();
        nullGenesis.Should().Throw<ArgumentNullException>();
        blankDescribe.Should().Throw<ArgumentException>();
        nullDescribe.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that canonicalizing a null document fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Canonicalizer_Canonicalize_ShouldThrowWhenDocumentIsNull()
    {
        var canonicalizer = new SqliteAuditRecordCanonicalizer();
        var act = () => canonicalizer.Canonicalize(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that canonical bytes are deterministic for the same document.
    /// </summary>
    /// <returns>A task that completes after determinism is asserted.</returns>
    [Fact]
    public async Task Canonicalizer_Canonicalize_ShouldBeDeterministic()
    {
        var canonicalizer = new SqliteAuditRecordCanonicalizer();
        var first = CreateDocument("canonical", "tenant-a");
        var second = CreateDocument("canonical", "tenant-a", null, first.OccurredAt, first.Id);

        canonicalizer.Canonicalize(first).Should().Equal(canonicalizer.Canonicalize(second));

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the canonical form excludes the hash itself but includes chain position and properties.
    /// </summary>
    /// <returns>A task that completes after the canonical scope is asserted.</returns>
    [Fact]
    public async Task Canonicalizer_Canonicalize_ShouldExcludeHashButIncludePositionAndProperties()
    {
        var canonicalizer = new SqliteAuditRecordCanonicalizer();
        var document = CreateDocument("canonical-scope", "tenant-a");
        document.Segment = "orders/2024";
        document.Sequence = 3;
        document.PreviousHash = "prev";
        document.Hash = "hash-one";

        var withFirstHash = canonicalizer.Canonicalize(document);

        document.Hash = "hash-two";
        var withSecondHash = canonicalizer.Canonicalize(document);
        withSecondHash.Should().Equal(withFirstHash);

        document.Sequence = 4;
        canonicalizer.Canonicalize(document).Should().NotEqual(withFirstHash);

        document.Sequence = 3;
        document.Properties["extra"] = "value";
        canonicalizer.Canonicalize(document).Should().NotEqual(withFirstHash);

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that a new SQLite audit record exposes empty chain and property defaults.
    /// </summary>
    /// <returns>A task that completes after the defaults are asserted.</returns>
    [Fact]
    public async Task Record_Defaults_ShouldExposeEmptyChainAndProperties()
    {
        var record = new SqliteAuditRecord();

        record.Action.Should().BeEmpty();
        record.Sequence.Should().Be(0);
        record.Segment.Should().BeNull();
        record.PreviousHash.Should().BeNull();
        record.Hash.Should().BeNull();
        record.HashScheme.Should().BeNull();
        record.Properties.Should().BeEmpty();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that canonical SQL paths expose repository-relative versioned scripts.
    /// </summary>
    /// <returns>A task that completes after the paths are asserted.</returns>
    [Fact]
    public async Task SchemaSqlPaths_ShouldExposeRepositoryRelativeVersionedScripts()
    {
        SqliteAuditSchemaSqlPaths.V1Create.Should().Be("src/LiteBus.Auditing.Storage.Sqlite/Sql/audit/v1/create.sql");
        SqliteAuditSchemaSqlPaths.V1EnsureIndexes.Should().Be("src/LiteBus.Auditing.Storage.Sqlite/Sql/audit/v1/ensure_indexes.sql");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that schema metadata exposes the current version, component, and SQL files.
    /// </summary>
    /// <returns>A task that completes after the metadata is asserted.</returns>
    [Fact]
    public async Task Schema_Metadata_ShouldExposeVersionComponentAndSqlFiles()
    {
        SqliteAuditSchema.CurrentSchemaVersion.Should().Be(1);
        SqliteAuditSchema.ComponentName.Should().Be(SqliteSchemaComponents.AuditRecords);
        SqliteAuditSchema.SqlFiles.Should().HaveCount(2);

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the create script renders default and custom table names.
    /// </summary>
    /// <returns>A task that completes after both scripts are asserted.</returns>
    [Fact]
    public async Task Schema_GetCreateScript_ShouldRenderDefaultAndCustomTableNames()
    {
        var defaults = SqliteAuditSchema.GetCreateScript();

        defaults.Should().Contain(SqliteIdentifier.Quote(new SqliteAuditStoreOptions().TableName));

        var custom = new SqliteAuditStoreOptions { TableName = "custom_records", HeadsTableName = "custom_heads", CheckpointsTableName = "custom_checkpoints" };
        var rendered = SqliteAuditSchema.GetCreateScript(custom);

        rendered.Should().Contain(SqliteIdentifier.Quote("custom_records"));
        rendered.Should().Contain(SqliteIdentifier.Quote("custom_heads"));
        rendered.Should().Contain(SqliteIdentifier.Quote("custom_checkpoints"));

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the create script includes triggers only when enabled.
    /// </summary>
    /// <returns>A task that completes after both scripts are asserted.</returns>
    [Fact]
    public async Task Schema_GetCreateScript_ShouldIncludeTriggersOnlyWhenEnabled()
    {
        var withoutTriggers = SqliteAuditSchema.GetCreateScript(new SqliteAuditStoreOptions { EnableAppendOnlyTriggers = false });
        var withTriggers = SqliteAuditSchema.GetCreateScript(new SqliteAuditStoreOptions { EnableAppendOnlyTriggers = true });

        withoutTriggers.Should().NotContain("append_only");
        withTriggers.Should().Contain("append_only");

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that ensuring the schema without a factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Schema_EnsureAsync_ShouldThrowWhenFactoryIsNull()
    {
        var act = async () => await SqliteAuditSchema.EnsureAsync(null!).ConfigureAwait(false);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that validating the schema without a factory fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Schema_ValidateAsync_ShouldThrowWhenFactoryIsNull()
    {
        var act = async () => await SqliteAuditSchema.ValidateAsync(null!).ConfigureAwait(false);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that ensuring then validating the default schema succeeds.
    /// </summary>
    /// <returns>A task that completes after ensure and validate succeed.</returns>
    [Fact]
    public async Task Schema_EnsureThenValidate_ShouldSucceed()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();

                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                await SqliteAuditSchema.ValidateAsync(factory, options).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that validating a missing schema reports drift.
    /// </summary>
    /// <returns>A task that completes after drift is reported.</returns>
    [Fact]
    public async Task Schema_ValidateWithoutEnsure_ShouldThrowDrift()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var act = async () => await SqliteAuditSchema.ValidateAsync(factory, new SqliteAuditStoreOptions()).ConfigureAwait(false);

                await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that validating with triggers enabled fails when triggers were not created.
    /// </summary>
    /// <returns>A task that completes after the missing triggers are reported.</returns>
    [Fact]
    public async Task Schema_ValidateWithTriggersAfterPlainEnsure_ShouldThrowDrift()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                await SqliteAuditSchema.EnsureAsync(factory, new SqliteAuditStoreOptions()).ConfigureAwait(false);

                var act = async () => await SqliteAuditSchema.ValidateAsync(factory, new SqliteAuditStoreOptions { EnableAppendOnlyTriggers = true }).ConfigureAwait(false);

                await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that custom table names are created and validated.
    /// </summary>
    /// <returns>A task that completes after custom tables are validated.</returns>
    [Fact]
    public async Task Schema_EnsureWithCustomTableNames_ShouldValidate()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions
                {
                    TableName = "edge_records",
                    HeadsTableName = "edge_heads",
                    CheckpointsTableName = "edge_checkpoints"
                };

                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                await SqliteAuditSchema.ValidateAsync(factory, options).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the diagnostic check exposes its stable probe name.
    /// </summary>
    /// <returns>A task that completes after the name is asserted.</returns>
    [Fact]
    public async Task DiagnosticCheck_Name_ShouldBeStableProbeName()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var check = new SqliteAuditSchemaDiagnosticCheck(new SqliteAuditStoreRegistration(factory, new SqliteAuditStoreOptions()));

                check.Name.Should().Be(SqliteAuditSchemaDiagnosticCheck.CheckName);
                SqliteAuditSchemaDiagnosticCheck.CheckName.Should().Be("auditing.sqlite.schema");

                await Task.CompletedTask.ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that constructing a diagnostic check without registration fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task DiagnosticCheck_ShouldThrowWhenRegistrationIsNull()
    {
        var act = () => new SqliteAuditSchemaDiagnosticCheck(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that the diagnostic check reports healthy after ensure and unhealthy without schema.
    /// </summary>
    /// <returns>A task that completes after both probe results are asserted.</returns>
    [Fact]
    public async Task DiagnosticCheck_ShouldReportHealthyAfterEnsureAndUnhealthyWithoutSchema()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var healthy = new SqliteAuditSchemaDiagnosticCheck(new SqliteAuditStoreRegistration(factory, options));

                var healthyResult = await healthy.CheckAsync().ConfigureAwait(false);

                healthyResult.Status.Should().Be(DiagnosticStatus.Healthy);
                healthyResult.Data.Should().ContainKey("recordsTableName");
            }
        }

        var missing = new SqliteTestDatabase();
        await using (missing.ConfigureAwait(false))
        {
            var factory = missing.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                var unhealthy = new SqliteAuditSchemaDiagnosticCheck(new SqliteAuditStoreRegistration(factory, options));

                var unhealthyResult = await unhealthy.CheckAsync().ConfigureAwait(false);

                unhealthyResult.Status.Should().Be(DiagnosticStatus.Unhealthy);
            }
        }
    }

    /// <summary>
    ///     Verifies that constructing an initializer without its dependencies fails.
    /// </summary>
    /// <returns>A task that completes after the null guards are asserted.</returns>
    [Fact]
    public async Task Initializer_ShouldThrowWhenDependenciesAreNull()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var registration = new SqliteAuditStoreRegistration(factory, new SqliteAuditStoreOptions());
                var owner = new SqliteDatabaseOwner<SqliteAuditModule>(factory, false);

                var nullOwner = () => new SqliteAuditSchemaInitializer(null!, registration);
                var nullRegistration = () => new SqliteAuditSchemaInitializer(owner, null!);

                nullOwner.Should().Throw<ArgumentNullException>();
                nullRegistration.Should().Throw<ArgumentNullException>();
            }
        }
    }

    /// <summary>
    ///     Verifies that the initializer creates the schema when enabled.
    /// </summary>
    /// <returns>A task that completes after the schema is validated.</returns>
    [Fact]
    public async Task Initializer_RunWithEnsureEnabled_ShouldCreateSchema()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                var registration = new SqliteAuditStoreRegistration(factory, options);
                var initializer = new SqliteAuditSchemaInitializer(new SqliteDatabaseOwner<SqliteAuditModule>(factory, false), registration);

                await initializer.RunAsync(CancellationToken.None).ConfigureAwait(false);
                await SqliteAuditSchema.ValidateAsync(factory, options).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the initializer does nothing when ensure and validate are disabled.
    /// </summary>
    /// <returns>A task that completes after the disabled run succeeds without tables.</returns>
    [Fact]
    public async Task Initializer_RunWithEnsureAndValidateDisabled_ShouldDoNothing()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions { EnsureSchemaCreationOnStartup = false, ValidateSchemaCreationOnStartup = false };
                var registration = new SqliteAuditStoreRegistration(factory, options);
                var initializer = new SqliteAuditSchemaInitializer(new SqliteDatabaseOwner<SqliteAuditModule>(factory, false), registration);

                await initializer.RunAsync(CancellationToken.None).ConfigureAwait(false);

                var act = async () => await SqliteAuditSchema.ValidateAsync(factory, new SqliteAuditStoreOptions()).ConfigureAwait(false);
                await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the initializer validates when validation is enabled but tables are missing.
    /// </summary>
    /// <returns>A task that completes after the missing schema is reported.</returns>
    [Fact]
    public async Task Initializer_RunWithValidateOnlyAndMissingSchema_ShouldThrowDrift()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions { EnsureSchemaCreationOnStartup = false, ValidateSchemaCreationOnStartup = true };
                var registration = new SqliteAuditStoreRegistration(factory, options);
                var initializer = new SqliteAuditSchemaInitializer(new SqliteDatabaseOwner<SqliteAuditModule>(factory, false), registration);

                var act = async () => await initializer.RunAsync(CancellationToken.None).ConfigureAwait(false);

                await act.Should().ThrowAsync<SqliteSchemaDriftException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that constructing a chain store without registration fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task ChainStore_Ctor_ShouldThrowWhenRegistrationIsNull()
    {
        var act = () => new SqliteAuditChainStore<SqliteAuditRecord>(null!);

        act.Should().Throw<ArgumentNullException>();

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that constructing a chain store with invalid options fails.
    /// </summary>
    /// <returns>A task that completes after the validation failure is asserted.</returns>
    [Fact]
    public async Task ChainStore_Ctor_ShouldThrowWhenOptionsAreInvalid()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var act = () => new SqliteAuditChainStore<SqliteAuditRecord>(
                    new SqliteAuditStoreRegistration(factory, new SqliteAuditStoreOptions { TableName = "" }));

                act.Should().Throw<ArgumentException>();
            }
        }
    }

    /// <summary>
    ///     Verifies that constructing a chain store for a document without identity fails.
    /// </summary>
    /// <returns>A task that completes after the missing identity is reported.</returns>
    [Fact]
    public async Task ChainStore_Ctor_ShouldThrowWhenDocumentHasNoReadableId()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var act = () => new SqliteAuditChainStore<AuditDocumentWithoutIdentity>(
                    new SqliteAuditStoreRegistration(factory, new SqliteAuditStoreOptions()));

                act.Should().Throw<InvalidOperationException>();
            }
        }
    }

    /// <summary>
    ///     Verifies that binding a store to a null connection or transaction fails.
    /// </summary>
    /// <returns>A task that completes after the null guards are asserted.</returns>
    [Fact]
    public async Task ChainStore_UseExistingConnection_ShouldThrowWhenArgumentsAreNull()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                var lease = await factory.OpenConnectionAsync(CancellationToken.None).ConfigureAwait(false);
                await using (lease.ConfigureAwait(false))
                {
                    using var transaction = lease.Connection.BeginTransaction();

                    var nullConnection = () => store.UseExistingConnection(null!, transaction);
                    var nullTransaction = () => store.UseExistingConnection(lease.Connection, null!);

                    nullConnection.Should().Throw<ArgumentNullException>();
                    nullTransaction.Should().Throw<ArgumentNullException>();
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that binding a store to a mismatched or closed connection fails.
    /// </summary>
    /// <returns>A task that completes after the invalid bindings are asserted.</returns>
    [Fact]
    public async Task ChainStore_UseExistingConnection_ShouldThrowWhenMismatchedOrClosed()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                var first = await factory.OpenConnectionAsync(CancellationToken.None).ConfigureAwait(false);
                await using (first.ConfigureAwait(false))
                {
                    var second = await factory.OpenConnectionAsync(CancellationToken.None).ConfigureAwait(false);
                    await using (second.ConfigureAwait(false))
                    {
                        using var transaction = second.Connection.BeginTransaction();

                        var mismatched = () => store.UseExistingConnection(first.Connection, transaction);
                        mismatched.Should().Throw<ArgumentException>();
                    }
                }

                var closedLease = await factory.OpenConnectionAsync(CancellationToken.None).ConfigureAwait(false);
                await using (closedLease.ConfigureAwait(false))
                {
                    using var closedTransaction = closedLease.Connection.BeginTransaction();
                    closedLease.Connection.Close();

                    var closedCall = () => store.UseExistingConnection(closedLease.Connection, closedTransaction);
                    closedCall.Should().Throw<ArgumentException>();
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that read, append, and stage guards reject invalid arguments.
    /// </summary>
    /// <returns>A task that completes after the guards are asserted.</returns>
    [Fact]
    public async Task ChainStore_ArgumentGuards_ShouldRejectInvalidArguments()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                var info = new AuditSegmentInfo("segment", null, new Dictionary<string, string>(StringComparer.Ordinal), BaseTime);
                var head = new AuditSegmentHead(info, 0, null, 0, null, null, false, 0);
                var document = CreateDocument("guard", "tenant-a");
                document.Segment = "segment";
                document.Sequence = 1;

                var nullHead = async () => await store.ReadHeadAsync(null!, CancellationToken.None).ConfigureAwait(false);
                var emptyHead = async () => await store.ReadHeadAsync("   ", CancellationToken.None).ConfigureAwait(false);
                var nullAppendSegment = async () => await store.AppendAsync(null!, head, [document], head, CancellationToken.None).ConfigureAwait(false);
                var nullExpected = async () => await store.AppendAsync("segment", null!, [document], head, CancellationToken.None).ConfigureAwait(false);
                var nullDocuments = async () => await store.AppendAsync("segment", head, null!, head, CancellationToken.None).ConfigureAwait(false);
                var nullUpdated = async () => await store.AppendAsync("segment", head, [document], null!, CancellationToken.None).ConfigureAwait(false);
                var nullStage = async () => await store.StageAsync(null!, document, null, CancellationToken.None).ConfigureAwait(false);
                var nullStageDocument = async () => await store.StageAsync("segment", null!, null, CancellationToken.None).ConfigureAwait(false);
                var nullOutOfBand = async () => await store.StageOutOfBandAsync("segment", null!, CancellationToken.None).ConfigureAwait(false);

                await nullHead.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                await emptyHead.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                await nullAppendSegment.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                await nullExpected.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
                await nullDocuments.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
                await nullUpdated.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
                await nullStage.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                await nullStageDocument.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
                await nullOutOfBand.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that staging a positioned document fails.
    /// </summary>
    /// <returns>A task that completes after the positioned documents are rejected.</returns>
    [Fact]
    public async Task ChainStore_Stage_ShouldThrowWhenDocumentAlreadyPositioned()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);

                var bySequence = CreateDocument("positioned-sequence", "tenant-a");
                bySequence.Sequence = 2;

                var byHash = CreateDocument("positioned-hash", "tenant-a");
                byHash.Hash = "hash";

                var byPrevious = CreateDocument("positioned-previous", "tenant-a");
                byPrevious.PreviousHash = "prev";

                var byScheme = CreateDocument("positioned-scheme", "tenant-a");
                byScheme.HashScheme = "sha256-v1";

                var sequence = async () => await store.StageOutOfBandAsync("segment", bySequence, CancellationToken.None).ConfigureAwait(false);
                var hash = async () => await store.StageOutOfBandAsync("segment", byHash, CancellationToken.None).ConfigureAwait(false);
                var previous = async () => await store.StageOutOfBandAsync("segment", byPrevious, CancellationToken.None).ConfigureAwait(false);
                var scheme = async () => await store.StageOutOfBandAsync("segment", byScheme, CancellationToken.None).ConfigureAwait(false);

                await sequence.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
                await hash.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
                await previous.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
                await scheme.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that list, read, checkpoint, erase, expire, and latest guards reject invalid arguments.
    /// </summary>
    /// <returns>A task that completes after the guards are asserted.</returns>
    [Fact]
    public async Task ChainStore_QueryGuards_ShouldRejectInvalidArguments()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);

                var nullList = async () => await CollectAsync(store.ListUnlinkedAsync(null!, null, CancellationToken.None)).ConfigureAwait(false);
                var negativeOlderThan = async () => await CollectAsync(store.ListUnlinkedAsync("segment", TimeSpan.FromSeconds(-1), CancellationToken.None)).ConfigureAwait(false);
                var negativeSegmentsOlderThan = async () => await CollectAsync(store.ListUnlinkedSegmentsAsync(TimeSpan.FromSeconds(-1), CancellationToken.None)).ConfigureAwait(false);
                var nullFilter = async () => await store.EraseAsync(null!, CancellationToken.None).ConfigureAwait(false);
                var nullLatest = async () => await store.GetLatestAsync(null!, CancellationToken.None).ConfigureAwait(false);
                var nullExpire = async () => await store.ExpireAsync(null!, CancellationToken.None).ConfigureAwait(false);
                var nullRead = async () => await CollectAsync(store.ReadSegmentAsync(null!, 0, null, CancellationToken.None)).ConfigureAwait(false);
                var negativeFrom = async () => await CollectAsync(store.ReadSegmentAsync("segment", -1, null, CancellationToken.None)).ConfigureAwait(false);
                var invertedRange = async () => await CollectAsync(store.ReadSegmentAsync("segment", 5, 2, CancellationToken.None)).ConfigureAwait(false);
                var nullCheckpoint = () => store.StoreCheckpointAsync(null!, CancellationToken.None);
                var emptyCheckpointId = async () => await store.ReadCheckpointAsync(Guid.Empty, CancellationToken.None).ConfigureAwait(false);
                var emptyMarkId = async () => await store.MarkPublishedAsync(Guid.Empty, null, CancellationToken.None).ConfigureAwait(false);
                var nullHeadsFilter = async () => await CollectAsync(store.ListHeadsAsync(null!, CancellationToken.None)).ConfigureAwait(false);

                await nullList.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                await negativeOlderThan.Should().ThrowAsync<ArgumentOutOfRangeException>().ConfigureAwait(false);
                await negativeSegmentsOlderThan.Should().ThrowAsync<ArgumentOutOfRangeException>().ConfigureAwait(false);
                await nullFilter.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
                await nullLatest.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                await nullExpire.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                await nullRead.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                await negativeFrom.Should().ThrowAsync<ArgumentOutOfRangeException>().ConfigureAwait(false);
                await invertedRange.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                nullCheckpoint.Should().Throw<ArgumentNullException>();
                await emptyCheckpointId.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                await emptyMarkId.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
                await nullHeadsFilter.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that staging twice overwrites rather than duplicates the staged row.
    /// </summary>
    /// <returns>A task that completes after the single staged row is asserted.</returns>
    [Fact]
    public async Task ChainStore_StageTwice_ShouldOverwriteRatherThanDuplicate()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                const string segment = "overwrite-segment";
                var document = CreateDocument("overwrite-marker", "tenant-a");

                await store.StageOutOfBandAsync(segment, document, CancellationToken.None).ConfigureAwait(false);
                await store.StageOutOfBandAsync(segment, document, CancellationToken.None).ConfigureAwait(false);

                var listed = await CollectAsync(store.ListUnlinkedAsync(segment, null, CancellationToken.None)).ConfigureAwait(false);

                listed.Should().ContainSingle();
                listed[0].Id.Should().Be(document.Id);
            }
        }
    }

    /// <summary>
    ///     Verifies that appending links staged rows and advances the head.
    /// </summary>
    /// <returns>A task that completes after the linked document and head are asserted.</returns>
    [Fact]
    public async Task ChainStore_Append_ShouldLinkStagedRowsAndAdvanceHead()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                const string segment = "linked-segment";

                await store.StageOutOfBandAsync(segment, CreateDocument("linked-one", "tenant-a"), CancellationToken.None).ConfigureAwait(false);

                var staged = await CollectAsync(store.ListUnlinkedAsync(segment, null, CancellationToken.None)).ConfigureAwait(false);
                var linked = staged[0];
                linked.Segment = segment;
                linked.Sequence = 1;
                linked.Hash = "hash-linked-one";
                linked.HashScheme = AuditHashChainOptions.DefaultSchemeName;

                var info = new AuditSegmentInfo(segment, "tenant-a", new Dictionary<string, string>(StringComparer.Ordinal), BaseTime);
                var expected = new AuditSegmentHead(info, 0, null, 0, null, null, false, 0);
                var updated = new AuditSegmentHead(info, 1, linked.Hash, 1, null, null, false, 1);

                await store.AppendAsync(segment, expected, [linked], updated, CancellationToken.None).ConfigureAwait(false);

                var head = await store.ReadHeadAsync(segment, CancellationToken.None).ConfigureAwait(false);
                head.Should().NotBeNull();
                head!.LastSequence.Should().Be(1);
                head.Count.Should().Be(1);

                var documents = await CollectAsync(store.ReadSegmentAsync(segment, 1, null, CancellationToken.None)).ConfigureAwait(false);
                documents.Should().ContainSingle();
                documents[0].Id.Should().Be(linked.Id);
            }
        }
    }

    /// <summary>
    ///     Verifies that an empty append moves the head without linking documents.
    /// </summary>
    /// <returns>A task that completes after the moved head is asserted.</returns>
    [Fact]
    public async Task ChainStore_AppendEmpty_ShouldMoveHeadOnly()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                const string segment = "empty-append";
                var info = new AuditSegmentInfo(segment, null, new Dictionary<string, string>(StringComparer.Ordinal), BaseTime);
                var expected = new AuditSegmentHead(info, 0, null, 0, null, null, false, 0);
                var updated = new AuditSegmentHead(info, 0, null, 0, 7, BaseTime, false, 1);

                await store.AppendAsync(segment, expected, [], updated, CancellationToken.None).ConfigureAwait(false);

                var head = await store.ReadHeadAsync(segment, CancellationToken.None).ConfigureAwait(false);
                head.Should().NotBeNull();
                head!.Version.Should().Be(1);

                var documents = await CollectAsync(store.ReadSegmentAsync(segment, 1, null, CancellationToken.None)).ConfigureAwait(false);
                documents.Should().BeEmpty();
            }
        }
    }

    /// <summary>
    ///     Verifies that an append with a stale expected version reports a head conflict.
    /// </summary>
    /// <returns>A task that completes after the conflict is reported.</returns>
    [Fact]
    public async Task ChainStore_AppendWithStaleVersion_ShouldThrowConflict()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                const string segment = "conflict-segment";

                await AppendRecordAsync(store, segment, "tenant-a", new Dictionary<string, string>(StringComparer.Ordinal), "conflict-first").ConfigureAwait(false);

                var info = new AuditSegmentInfo(segment, "tenant-a", new Dictionary<string, string>(StringComparer.Ordinal), BaseTime);
                var stale = new AuditSegmentHead(info, 0, null, 0, null, null, false, 0);
                var retry = CreateDocument("conflict-retry", "tenant-a");
                retry.Segment = segment;
                retry.Sequence = 2;
                retry.Hash = "hash-retry";
                var updated = new AuditSegmentHead(info, 2, retry.Hash, 2, null, null, false, 2);

                var act = async () => await store.AppendAsync(segment, stale, [retry], updated, CancellationToken.None).ConfigureAwait(false);

                await act.Should().ThrowAsync<AuditHeadConflictException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that appends with mismatched segments, unordered sequences, and duplicate links fail.
    /// </summary>
    /// <returns>A task that completes after each invalid append is rejected.</returns>
    [Fact]
    public async Task ChainStore_AppendInvalidDocuments_ShouldThrow()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                const string segment = "invalid-docs";
                var info = new AuditSegmentInfo(segment, null, new Dictionary<string, string>(StringComparer.Ordinal), BaseTime);
                var expected = new AuditSegmentHead(info, 0, null, 0, null, null, false, 0);

                var wrongSegmentDocument = CreateDocument("wrong-segment", "tenant-a");
                wrongSegmentDocument.Segment = "other";
                wrongSegmentDocument.Sequence = 1;
                var wrongUpdated = new AuditSegmentHead(info, 1, "hash", 1, null, null, false, 1);
                var wrongSegment = async () => await store.AppendAsync(segment, expected, [wrongSegmentDocument], wrongUpdated, CancellationToken.None).ConfigureAwait(false);

                var first = CreateDocument("ordered-one", "tenant-a");
                first.Segment = segment;
                first.Sequence = 2;
                var second = CreateDocument("ordered-two", "tenant-a");
                second.Segment = segment;
                second.Sequence = 2;
                var unorderedUpdated = new AuditSegmentHead(info, 2, "hash", 2, null, null, false, 1);
                var unordered = async () => await store.AppendAsync(segment, expected, [first, second], unorderedUpdated, CancellationToken.None).ConfigureAwait(false);

                var otherInfo = new AuditSegmentInfo("other", null, new Dictionary<string, string>(StringComparer.Ordinal), BaseTime);
                var otherUpdated = new AuditSegmentHead(otherInfo, 1, "hash", 1, null, null, false, 1);
                var otherTarget = async () => await store.AppendAsync(segment, expected, [], otherUpdated, CancellationToken.None).ConfigureAwait(false);

                await wrongSegment.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
                await unordered.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
                await otherTarget.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that appending an already linked document fails.
    /// </summary>
    /// <returns>A task that completes after the duplicate link is rejected.</returns>
    [Fact]
    public async Task ChainStore_AppendAlreadyLinkedDocument_ShouldThrow()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                const string segment = "already-linked";

                await AppendRecordAsync(store, segment, "tenant-a", new Dictionary<string, string>(StringComparer.Ordinal), "linked-marker").ConfigureAwait(false);

                var linked = await CollectAsync(store.ReadSegmentAsync(segment, 1, null, CancellationToken.None)).ConfigureAwait(false);
                var info = new AuditSegmentInfo(segment, "tenant-a", new Dictionary<string, string>(StringComparer.Ordinal), BaseTime);
                var expected = await store.ReadHeadAsync(segment, CancellationToken.None).ConfigureAwait(false);
                var updated = new AuditSegmentHead(info, 2, "hash-two", 2, null, null, false, expected!.Version + 1);

                var act = async () => await store.AppendAsync(segment, expected, [linked[0]], updated, CancellationToken.None).ConfigureAwait(false);

                await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that reading an unknown head or segment returns empty results.
    /// </summary>
    /// <returns>A task that completes after the empty results are asserted.</returns>
    [Fact]
    public async Task ChainStore_ReadMissingSegment_ShouldReturnEmptyResults()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);

                (await store.ReadHeadAsync("missing", CancellationToken.None).ConfigureAwait(false)).Should().BeNull();

                var documents = await CollectAsync(store.ReadSegmentAsync("missing", 1, null, CancellationToken.None)).ConfigureAwait(false);
                documents.Should().BeEmpty();

                var latest = await store.GetLatestAsync("missing", CancellationToken.None).ConfigureAwait(false);
                latest.Should().BeNull();

                var missingCheckpoint = await store.ReadCheckpointAsync(Guid.NewGuid(), CancellationToken.None).ConfigureAwait(false);
                missingCheckpoint.Should().BeNull();

                var unpublished = await CollectAsync(store.ListUnpublishedAsync(CancellationToken.None)).ConfigureAwait(false);
                unpublished.Should().BeEmpty();

                var heads = await CollectAsync(store.ListHeadsAsync(new AuditSegmentFilter(), CancellationToken.None)).ConfigureAwait(false);
                heads.Should().BeEmpty();
            }
        }
    }

    /// <summary>
    ///     Verifies that the older-than filter hides recently staged documents and segments.
    /// </summary>
    /// <returns>A task that completes after the filtered and unfiltered listings are asserted.</returns>
    [Fact]
    public async Task ChainStore_ListUnlinkedWithOlderThan_ShouldFilterRecentDocuments()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                const string segment = "age-filter";

                await store.StageOutOfBandAsync(segment, CreateDocument("recent", "tenant-a"), CancellationToken.None).ConfigureAwait(false);

                var all = await CollectAsync(store.ListUnlinkedAsync(segment, null, CancellationToken.None)).ConfigureAwait(false);
                var aged = await CollectAsync(store.ListUnlinkedAsync(segment, TimeSpan.FromHours(1), CancellationToken.None)).ConfigureAwait(false);
                var segments = await CollectAsync(store.ListUnlinkedSegmentsAsync(TimeSpan.FromHours(1), CancellationToken.None)).ConfigureAwait(false);

                all.Should().ContainSingle();
                aged.Should().BeEmpty();
                segments.Should().BeEmpty();
            }
        }
    }

    /// <summary>
    ///     Verifies that listing heads honors tenant, attribute, and expiry filters.
    /// </summary>
    /// <returns>A task that completes after the filtered heads are asserted.</returns>
    [Fact]
    public async Task ChainStore_ListHeads_ShouldHonorTenantAttributeAndExpiryFilters()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);

                await AppendRecordAsync(store, "tax", "customer-a", new Dictionary<string, string>(StringComparer.Ordinal) { ["class"] = "tax" }, "tax-marker").ConfigureAwait(false);
                await AppendRecordAsync(store, "operations", "customer-b", new Dictionary<string, string>(StringComparer.Ordinal) { ["class"] = "operations" }, "ops-marker").ConfigureAwait(false);

                var byTenant = await CollectAsync(store.ListHeadsAsync(new AuditSegmentFilter(TenantId: "customer-a"), CancellationToken.None)).ConfigureAwait(false);
                byTenant.Select(head => head.Info.Key).Should().Equal(["tax"]);

                var byAttribute = await CollectAsync(
                    store.ListHeadsAsync(new AuditSegmentFilter(Attributes: new Dictionary<string, string>(StringComparer.Ordinal) { ["class"] = "operations" }), CancellationToken.None)).ConfigureAwait(false);
                byAttribute.Select(head => head.Info.Key).Should().Equal(["operations"]);

                await store.ExpireAsync("tax", CancellationToken.None).ConfigureAwait(false);

                var withoutExpired = await CollectAsync(store.ListHeadsAsync(new AuditSegmentFilter(), CancellationToken.None)).ConfigureAwait(false);
                withoutExpired.Select(head => head.Info.Key).Should().Equal(["operations"]);

                var withExpired = await CollectAsync(store.ListHeadsAsync(new AuditSegmentFilter(IncludeExpired: true), CancellationToken.None)).ConfigureAwait(false);
                withExpired.Should().HaveCount(2);
            }
        }
    }

    /// <summary>
    ///     Verifies that storing the same checkpoint twice overwrites rather than duplicates.
    /// </summary>
    /// <returns>A task that completes after the overwritten checkpoint is asserted.</returns>
    [Fact]
    public async Task ChainStore_StoreCheckpointTwice_ShouldOverwrite()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                var id = Guid.NewGuid();

                await store.StoreCheckpointAsync(CreateCheckpoint(id, "checkpoint-segment", 1), CancellationToken.None).ConfigureAwait(false);
                await store.StoreCheckpointAsync(CreateCheckpoint(id, "checkpoint-segment", 2), CancellationToken.None).ConfigureAwait(false);

                var stored = await store.ReadCheckpointAsync(id, CancellationToken.None).ConfigureAwait(false);
                stored.Should().NotBeNull();
                stored!.Sequence.Should().Be(2);
            }
        }
    }

    /// <summary>
    ///     Verifies that checkpoint publish state transitions through pending, published, and failure.
    /// </summary>
    /// <returns>A task that completes after each publish transition is asserted.</returns>
    [Fact]
    public async Task ChainStore_MarkPublished_ShouldTransitionPublishState()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                var id = Guid.NewGuid();

                await store.StoreCheckpointAsync(CreateCheckpoint(id, "publish-segment", 1), CancellationToken.None).ConfigureAwait(false);

                var pending = await CollectAsync(store.ListUnpublishedAsync(CancellationToken.None)).ConfigureAwait(false);
                pending.Should().ContainSingle();

                await store.MarkPublishedAsync(id, "transient-error", CancellationToken.None).ConfigureAwait(false);

                var afterFailure = await store.ReadCheckpointAsync(id, CancellationToken.None).ConfigureAwait(false);
                afterFailure.Should().NotBeNull();
                afterFailure!.PublishAttempts.Should().Be(1);
                afterFailure.LastPublishError.Should().Be("transient-error");
                afterFailure.PublishState.Should().Be(CheckpointPublishState.Pending);

                await store.MarkPublishedAsync(id, null, CancellationToken.None).ConfigureAwait(false);

                var afterSuccess = await store.ReadCheckpointAsync(id, CancellationToken.None).ConfigureAwait(false);
                afterSuccess!.PublishState.Should().Be(CheckpointPublishState.Published);
                afterSuccess.PublishAttempts.Should().Be(2);

                var remaining = await CollectAsync(store.ListUnpublishedAsync(CancellationToken.None)).ConfigureAwait(false);
                remaining.Should().BeEmpty();

                await store.MarkPublishedAsync(Guid.NewGuid(), null, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that the latest checkpoint is the highest sequence for the segment.
    /// </summary>
    /// <returns>A task that completes after the latest checkpoint is asserted.</returns>
    [Fact]
    public async Task ChainStore_GetLatest_ShouldReturnHighestSequence()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                const string segment = "latest-segment";

                await store.StoreCheckpointAsync(CreateCheckpoint(Guid.NewGuid(), segment, 1), CancellationToken.None).ConfigureAwait(false);
                var secondId = Guid.NewGuid();
                await store.StoreCheckpointAsync(CreateCheckpoint(secondId, segment, 2), CancellationToken.None).ConfigureAwait(false);

                var latest = await store.GetLatestAsync(segment, CancellationToken.None).ConfigureAwait(false);

                latest.Should().NotBeNull();
                latest!.Sequence.Should().Be(2);
                latest.Id.Should().Be(secondId);
            }
        }
    }

    /// <summary>
    ///     Verifies that erasing by tenant removes staged rows and matching segments.
    /// </summary>
    /// <returns>A task that completes after erasure is asserted.</returns>
    [Fact]
    public async Task ChainStore_EraseByTenant_ShouldRemoveMatchingRecordsHeadsAndCheckpoints()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);

                await AppendRecordAsync(store, "erase-tax", "customer-a", new Dictionary<string, string>(StringComparer.Ordinal), "erase-pii").ConfigureAwait(false);
                await AppendRecordAsync(store, "erase-ops", "customer-b", new Dictionary<string, string>(StringComparer.Ordinal), "keep-marker").ConfigureAwait(false);
                await store.StageOutOfBandAsync("staged-erase", CreateDocument("staged-erase-marker", "customer-a"), CancellationToken.None).ConfigureAwait(false);

                await store.EraseAsync(new AuditSegmentFilter(TenantId: "customer-a"), CancellationToken.None).ConfigureAwait(false);

                (await store.ReadHeadAsync("erase-tax", CancellationToken.None).ConfigureAwait(false)).Should().BeNull();
                (await store.ReadHeadAsync("erase-ops", CancellationToken.None).ConfigureAwait(false)).Should().NotBeNull();

                var staged = await CollectAsync(store.ListUnlinkedAsync("staged-erase", null, CancellationToken.None)).ConfigureAwait(false);
                staged.Should().BeEmpty();
            }
        }
    }

    /// <summary>
    ///     Verifies that expiring removes rows, marks the head, and rejects further appends.
    /// </summary>
    /// <returns>A task that completes after expiry and its guards are asserted.</returns>
    [Fact]
    public async Task ChainStore_Expire_ShouldRemoveRowsMarkHeadAndRejectFurtherAppends()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                const string segment = "expiry-segment";

                await AppendRecordAsync(store, segment, "tenant-a", new Dictionary<string, string>(StringComparer.Ordinal), "expiry-marker").ConfigureAwait(false);
                await store.ExpireAsync(segment, CancellationToken.None).ConfigureAwait(false);

                var head = await store.ReadHeadAsync(segment, CancellationToken.None).ConfigureAwait(false);
                head.Should().NotBeNull();
                head!.Expired.Should().BeTrue();

                var documents = await CollectAsync(store.ReadSegmentAsync(segment, 1, null, CancellationToken.None)).ConfigureAwait(false);
                documents.Should().BeEmpty();

                var info = new AuditSegmentInfo(segment, "tenant-a", new Dictionary<string, string>(StringComparer.Ordinal), BaseTime);
                var retry = CreateDocument("expiry-retry", "tenant-a");
                retry.Segment = segment;
                retry.Sequence = 2;
                retry.Hash = "hash-retry";
                var updated = new AuditSegmentHead(info, 2, retry.Hash, 2, null, null, false, head.Version + 1);

                var appendAfterExpiry = async () => await store.AppendAsync(segment, head, [retry], updated, CancellationToken.None).ConfigureAwait(false);
                var expireAgain = async () => await store.ExpireAsync(segment, CancellationToken.None).ConfigureAwait(false);
                var expireMissing = async () => await store.ExpireAsync("missing-segment", CancellationToken.None).ConfigureAwait(false);

                await appendAfterExpiry.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
                await expireAgain.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
                await expireMissing.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that a bound store writes and reads inside the caller transaction.
    /// </summary>
    /// <returns>A task that completes after the bound write is committed and read back.</returns>
    [Fact]
    public async Task ChainStore_UseExistingConnection_ShouldWriteAndReadInCallerTransaction()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                const string segment = "bound-segment";

                var lease = await factory.OpenConnectionAsync(CancellationToken.None).ConfigureAwait(false);
                await using (lease.ConfigureAwait(false))
                {
                    using var transaction = lease.Connection.BeginTransaction();
                    var bound = store.UseExistingConnection(lease.Connection, transaction);

                    await bound.StageOutOfBandAsync(segment, CreateDocument("bound-marker", "tenant-a"), CancellationToken.None).ConfigureAwait(false);

                    var listed = await CollectAsync(bound.ListUnlinkedAsync(segment, null, CancellationToken.None)).ConfigureAwait(false);
                    listed.Should().ContainSingle();

                    transaction.Commit();
                }

                var unbound = await CollectAsync(store.ListUnlinkedAsync(segment, null, CancellationToken.None)).ConfigureAwait(false);
                unbound.Should().ContainSingle();
            }
        }
    }

    /// <summary>
    ///     Verifies that a cancelled token cancels segment reads.
    /// </summary>
    /// <returns>A task that completes after cancellation is observed.</returns>
    [Fact]
    public async Task ChainStore_ReadSegmentWithCancelledToken_ShouldThrowOperationCanceled()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                using var cancelled = new CancellationTokenSource();
                await cancelled.CancelAsync().ConfigureAwait(false);

                var enumerator = store.ReadSegmentAsync("segment", 1, null, cancelled.Token).GetAsyncEnumerator(cancelled.Token);

                try
                {
                    var act = async () => await enumerator.MoveNextAsync().ConfigureAwait(false);

                    await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
                }
                finally
                {
                    await enumerator.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that constructing a trail without its store, mapper, or segmenter fails.
    /// </summary>
    /// <returns>A task that completes after the null guards are asserted.</returns>
    [Fact]
    public async Task Trail_Ctor_ShouldThrowWhenDependenciesAreNull()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                var store = CreateStore(factory, options);
                var mapper = new SqliteAuditRecordMapper();
                var segmenter = new SqliteAuditRecordSegmenter();

                var nullStore = () => new SqliteAuditTrail<SqliteAuditRecord>(null!, mapper, segmenter);
                var nullMapper = () => new SqliteAuditTrail<SqliteAuditRecord>(store, null!, segmenter);
                var nullSegmenter = () => new SqliteAuditTrail<SqliteAuditRecord>(store, mapper, null!);

                nullStore.Should().Throw<ArgumentNullException>();
                nullMapper.Should().Throw<ArgumentNullException>();
                nullSegmenter.Should().Throw<ArgumentNullException>();
            }
        }
    }

    /// <summary>
    ///     Verifies that writing a null record fails.
    /// </summary>
    /// <returns>A task that completes after the null guard is asserted.</returns>
    [Fact]
    public async Task Trail_WriteAsync_ShouldThrowWhenRecordIsNull()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var trail = new SqliteAuditTrail<SqliteAuditRecord>(
                    CreateStore(factory, options),
                    new SqliteAuditRecordMapper(),
                    new SqliteAuditRecordSegmenter());

                var act = async () => await trail.WriteAsync(null!).ConfigureAwait(false);

                await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that a blank segment from the segmenter is reported.
    /// </summary>
    /// <returns>A task that completes after the blank segment is reported.</returns>
    [Fact]
    public async Task Trail_WriteAsync_ShouldThrowWhenSegmenterReturnsBlank()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var trail = new SqliteAuditTrail<SqliteAuditRecord>(
                    CreateStore(factory, options),
                    new SqliteAuditRecordMapper(),
                    new BlankSegmenter());

                var act = async () => await trail.WriteAsync(CreateRecord("blank-segment", AuditOutcome.Succeeded, "tenant-a")).ConfigureAwait(false);

                await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Verifies that a successful record is staged and readable as unlinked.
    /// </summary>
    /// <returns>A task that completes after the staged record is found.</returns>
    [Fact]
    public async Task Trail_WriteSucceeded_ShouldStageUnlinkedDocument()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                var trail = new SqliteAuditTrail<SqliteAuditRecord>(store, new SqliteAuditRecordMapper(), new SqliteAuditRecordSegmenter());
                var record = CreateRecord("trail-success", AuditOutcome.Succeeded, "tenant-a");

                await trail.WriteAsync(record).ConfigureAwait(false);

                var stored = await FindUnlinkedAsync(store, record).ConfigureAwait(false);
                stored.Should().NotBeNull();
                stored!.Action.Should().Be("trail-success");
            }
        }
    }

    /// <summary>
    ///     Verifies that an intent record is staged without joining a business transaction.
    /// </summary>
    /// <returns>A task that completes after the intent record is found.</returns>
    [Fact]
    public async Task Trail_WriteIntent_ShouldStageWithoutBusinessTransaction()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var store = CreateStore(factory, options);
                var trail = new SqliteAuditTrail<SqliteAuditRecord>(store, new SqliteAuditRecordMapper(), new SqliteAuditRecordSegmenter());
                var record = CreateRecord("trail-intent", AuditOutcome.Intent, "tenant-a");

                await trail.WriteAsync(record).ConfigureAwait(false);

                var stored = await FindUnlinkedAsync(store, record).ConfigureAwait(false);
                stored.Should().NotBeNull();
                stored!.Outcome.Should().Be(AuditOutcome.Intent);
            }
        }
    }

    /// <summary>
    ///     Verifies that a successful record joins an active business transaction instead of rolling it back.
    /// </summary>
    /// <returns>A task that completes after the active transaction is preserved.</returns>
    [Fact]
    public async Task Trail_WriteSucceededWithActiveTransaction_ShouldPreserveTransaction()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var unitOfWork = new SqliteUnitOfWork(factory);
                await using (unitOfWork.ConfigureAwait(false))
                {
                    var services = new ServiceCollection()
                        .AddSingleton<ISqliteTransactionProvider>(unitOfWork)
                        .BuildServiceProvider();
                    await using (services.ConfigureAwait(false))
                    {
                        var store = CreateStore(factory, options);
                        var trail = new SqliteAuditTrail<SqliteAuditRecord>(
                            store,
                            new SqliteAuditRecordMapper(),
                            new SqliteAuditRecordSegmenter(),
                            services);

                        await unitOfWork.BeginAsync().ConfigureAwait(false);

                        await trail.WriteAsync(CreateRecord("trail-tx-success", AuditOutcome.Succeeded, "tenant-a")).ConfigureAwait(false);

                        unitOfWork.TryGetCurrent(out _, out _).Should().BeTrue();
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that a failed record survives the business rollback on its own connection.
    /// </summary>
    /// <returns>A task that completes after the failed record survives and the business row is gone.</returns>
    [Fact]
    public async Task Trail_WriteFailedWithActiveTransaction_ShouldSurviveRollback()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteAuditStoreOptions();
                await SqliteAuditSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                await database.ExecuteNonQueryAsync("CREATE TABLE business_rows (id INTEGER PRIMARY KEY);").ConfigureAwait(false);
                var unitOfWork = new SqliteUnitOfWork(factory);
                await using (unitOfWork.ConfigureAwait(false))
                {
                    var services = new ServiceCollection()
                        .AddSingleton<ISqliteTransactionProvider>(unitOfWork)
                        .BuildServiceProvider();
                    await using (services.ConfigureAwait(false))
                    {
                        var store = CreateStore(factory, options);
                        var trail = new SqliteAuditTrail<SqliteAuditRecord>(
                            store,
                            new SqliteAuditRecordMapper(),
                            new SqliteAuditRecordSegmenter(),
                            services);
                        var record = CreateRecord("trail-tx-failed", AuditOutcome.Failed, "tenant-a");

                        await unitOfWork.BeginAsync().ConfigureAwait(false);
                        unitOfWork.TryGetCurrent(out var connection, out var transaction).Should().BeTrue();
                        using (var command = connection!.CreateCommand())
                        {
                            command.Transaction = transaction;
                            command.CommandText = "INSERT INTO business_rows (id) VALUES (1);";
                            await command.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
                        }

                        await trail.WriteAsync(record).ConfigureAwait(false);

                        unitOfWork.TryGetCurrent(out _, out _).Should().BeFalse();
                        var stored = await FindUnlinkedAsync(store, record).ConfigureAwait(false);
                        stored.Should().NotBeNull();
                        stored!.Outcome.Should().Be(AuditOutcome.Failed);
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Builds the auditing composition with an application-owned SQLite factory.
    /// </summary>
    /// <param name="factory">The connection factory shared with the test.</param>
    /// <param name="options">The audit table options.</param>
    /// <param name="registerTwice">Whether to register the SQLite store twice to cover idempotence.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildProvider(SqliteConnectionFactory factory, SqliteAuditStoreOptions options, bool registerTwice)
    {
        var services = new ServiceCollection();
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddAuditing(auditing =>
            {
                auditing.ForCommands();
                auditing.UseSqliteStore(sqlite =>
                {
                    sqlite.UseConnectionFactory(factory);
                    sqlite.UseOptions(options);
                    sqlite.DisableSchemaInitialization();
                });

                if (registerTwice)
                {
                    auditing.UseSqliteStore(sqlite =>
                    {
                        sqlite.UseConnectionFactory(factory);
                        sqlite.UseOptions(options);
                        sqlite.DisableSchemaInitialization();
                    });
                }
            });
        });

        return services.BuildServiceProvider();
    }

    /// <summary>
    ///     Creates a closed SQLite chain store for direct contract-style operations.
    /// </summary>
    /// <param name="factory">The connection factory.</param>
    /// <param name="options">The audit table options.</param>
    /// <returns>The chain store under test.</returns>
    private static SqliteAuditChainStore<SqliteAuditRecord> CreateStore(
        SqliteConnectionFactory factory,
        SqliteAuditStoreOptions options)
    {
        return new SqliteAuditChainStore<SqliteAuditRecord>(new SqliteAuditStoreRegistration(factory, options));
    }

    /// <summary>
    ///     Creates one audit checkpoint for the given segment and sequence.
    /// </summary>
    /// <param name="id">The checkpoint identity.</param>
    /// <param name="segment">The checkpoint segment.</param>
    /// <param name="sequence">The checkpoint sequence.</param>
    /// <returns>The checkpoint to store.</returns>
    private static AuditCheckpoint CreateCheckpoint(Guid id, string segment, long sequence)
    {
        return new AuditCheckpoint(
            id,
            segment,
            sequence,
            sequence,
            "hash-" + sequence,
            AuditHashChainOptions.DefaultSchemeName,
            AuditCheckpointKind.Regular,
            BaseTime);
    }

    /// <summary>
    ///     Appends one linked document and creates its segment head.
    /// </summary>
    /// <param name="store">The chain store.</param>
    /// <param name="segment">The segment key.</param>
    /// <param name="tenantId">The segment tenant.</param>
    /// <param name="attributes">The segment attributes.</param>
    /// <param name="marker">The document marker.</param>
    /// <returns>A task that completes after the append commits.</returns>
    private static async Task AppendRecordAsync(
        IAuditChainStore<SqliteAuditRecord> store,
        string segment,
        string tenantId,
        IReadOnlyDictionary<string, string> attributes,
        string marker)
    {
        var info = new AuditSegmentInfo(segment, tenantId, attributes, BaseTime);
        var expected = new AuditSegmentHead(info, 0, null, 0, null, null, false, 0);
        var document = CreateDocument(marker, tenantId);
        document.Segment = segment;
        document.Sequence = 1;
        document.Hash = "hash-" + marker;
        document.HashScheme = AuditHashChainOptions.DefaultSchemeName;
        var updated = new AuditSegmentHead(info, 1, document.Hash, 1, null, null, false, 1);

        await store.AppendAsync(segment, expected, [document], updated, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///     Creates one audit record with actor and target data.
    /// </summary>
    /// <param name="action">The action marker.</param>
    /// <param name="outcome">The mediation outcome.</param>
    /// <param name="tenantId">The tenant identifier.</param>
    /// <returns>The audit record to write.</returns>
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
            TenantId = tenantId,
            Properties = new Dictionary<string, string>(StringComparer.Ordinal) { ["pii"] = "property-" + action }
        };
    }

    /// <summary>
    ///     Creates one unlinked SQLite audit document carrying a marker and optional tenant.
    /// </summary>
    /// <param name="marker">The marker stored in the action and PII fields.</param>
    /// <param name="tenantId">The optional tenant identifier.</param>
    /// <param name="category">The optional category.</param>
    /// <param name="occurredAt">The optional timestamp, defaulting to the baseline.</param>
    /// <param name="id">The optional identity, defaulting to a new identifier.</param>
    /// <returns>The unlinked document.</returns>
    private static SqliteAuditRecord CreateDocument(string marker, string? tenantId = null, string? category = null, DateTimeOffset? occurredAt = null, Guid? id = null)
    {
        return new SqliteAuditRecord
        {
            Id = id ?? Guid.NewGuid(),
            Action = marker,
            ActorId = "actor-" + marker,
            ActorDisplayName = "display-" + marker,
            TargetId = "target-" + marker,
            Outcome = AuditOutcome.Succeeded,
            OccurredAt = occurredAt ?? BaseTime,
            Category = category,
            TenantId = tenantId,
            Properties = new Dictionary<string, string>(StringComparer.Ordinal) { ["pii"] = "property-" + marker }
        };
    }

    /// <summary>
    ///     Finds one unlinked document by its record identity.
    /// </summary>
    /// <param name="store">The chain store.</param>
    /// <param name="record">The record whose mapped document should be found.</param>
    /// <returns>The stored document, or <see langword="null" /> when it is absent.</returns>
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
        var documents = await CollectAsync(store.ListUnlinkedAsync(segment, null, CancellationToken.None)).ConfigureAwait(false);
        return documents.SingleOrDefault(document => document.Id == record.Id);
    }

    /// <summary>
    ///     Drains an asynchronous stream into a list while preserving enumeration order.
    /// </summary>
    /// <typeparam name="T">The streamed item type.</typeparam>
    /// <param name="source">The stream to drain.</param>
    /// <returns>The streamed items in enumeration order.</returns>
    private static async Task<IReadOnlyList<T>> CollectAsync<T>(IAsyncEnumerable<T> source)
    {
        List<T> items = [];
        var enumerator = source.GetAsyncEnumerator(CancellationToken.None);

        try
        {
            while (await enumerator.MoveNextAsync().ConfigureAwait(false))
            {
                items.Add(enumerator.Current);
            }
        }
        finally
        {
            await enumerator.DisposeAsync().ConfigureAwait(false);
        }

        return items;
    }

    /// <summary>
    ///     Returns a segmenter that reports a blank segment to cover trail validation.
    /// </summary>
    private sealed class BlankSegmenter : IAuditSegmenter<SqliteAuditRecord>
    {
        /// <summary>
        ///     Returns a blank segment for any document.
        /// </summary>
        /// <param name="document">The document to segment.</param>
        /// <returns>A blank segment.</returns>
        public string SegmentOf(SqliteAuditRecord document)
        {
            return string.Empty;
        }

        /// <summary>
        ///     Creates no genesis document.
        /// </summary>
        /// <param name="segment">The segment key.</param>
        /// <param name="first">The first document.</param>
        /// <returns><see langword="null" />.</returns>
        public SqliteAuditRecord? CreateGenesis(string segment, SqliteAuditRecord first)
        {
            return null;
        }

        /// <summary>
        ///     Describes the blank segment.
        /// </summary>
        /// <param name="segment">The segment key.</param>
        /// <param name="first">The first document.</param>
        /// <returns>The segment description.</returns>
        public AuditSegmentInfo DescribeSegment(string segment, SqliteAuditRecord first)
        {
            return new AuditSegmentInfo(segment, null, new Dictionary<string, string>(StringComparer.Ordinal), BaseTime);
        }
    }

    /// <summary>
    ///     Carries chain position without an identity to cover missing identity handling.
    /// </summary>
    private sealed class AuditDocumentWithoutIdentity : IAuditChainDocument
    {
        /// <summary>
        ///     Gets or sets the tenant.
        /// </summary>
        public string? TenantId { get; set; }

        /// <summary>
        ///     Gets or sets the segment.
        /// </summary>
        public string? Segment { get; set; }

        /// <summary>
        ///     Gets or sets the sequence.
        /// </summary>
        public long Sequence { get; set; }

        /// <summary>
        ///     Gets or sets the previous hash.
        /// </summary>
        public string? PreviousHash { get; set; }

        /// <summary>
        ///     Gets or sets the hash.
        /// </summary>
        public string? Hash { get; set; }

        /// <summary>
        ///     Gets or sets the hash scheme.
        /// </summary>
        public string? HashScheme { get; set; }
    }
}
