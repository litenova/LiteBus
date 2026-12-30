using System;
using System.Collections.Generic;

namespace LiteBus.Storage.PostgreSql;

/// <summary>
///     Describes the SQL scripts and version metadata for one LiteBus PostgreSQL store component.
/// </summary>
internal sealed class PostgreSqlComponentSchemaDefinition
{
    public required string Component { get; init; }

    public required int CurrentSchemaVersion { get; init; }

    public required IReadOnlyList<IReadOnlyList<string>> VersionColumnSets { get; init; }

    public IReadOnlyList<PostgreSqlSchemaUpgradeScript> UpgradeScripts { get; init; } = [];

    public required IReadOnlyDictionary<string, string> RequiredColumnDataTypes { get; init; }

    public required IReadOnlyList<PostgreSqlSchemaSqlFile> SqlFiles { get; init; }

    public required Func<IPostgreSqlStoreTableOptions, string> BuildBaselineCreateScript { get; init; }

    public required Func<IPostgreSqlStoreTableOptions, string> BuildEnsureIndexesScript { get; init; }

    public required Func<IPostgreSqlStoreTableOptions, string> BuildCreateScript { get; init; }

    public required Func<IPostgreSqlStoreTableOptions, string> CreateLockKey { get; init; }

    public required Func<IPostgreSqlStoreTableOptions, IReadOnlyList<string>> GetRequiredIndexNames { get; init; }
}
