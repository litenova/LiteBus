using System;
using System.Collections.Generic;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Describes the SQL scripts and version metadata for one LiteBus SQLite store component.
/// </summary>
internal sealed class SqliteComponentSchemaDefinition
{
    public required string Component { get; init; }

    public required int CurrentSchemaVersion { get; init; }

    public required IReadOnlyList<IReadOnlyList<string>> VersionColumnSets { get; init; }

    public IReadOnlyList<SqliteSchemaUpgradeScript> UpgradeScripts { get; init; } = [];

    public required IReadOnlyDictionary<string, string> RequiredColumnDataTypes { get; init; }

    public required IReadOnlyList<SqliteSchemaSqlFile> SqlFiles { get; init; }

    public required Func<ISqliteStoreTableOptions, string> BuildBaselineCreateScript { get; init; }

    public required Func<ISqliteStoreTableOptions, string> BuildEnsureIndexesScript { get; init; }

    public required Func<ISqliteStoreTableOptions, string> BuildCreateScript { get; init; }

    public required Func<ISqliteStoreTableOptions, IReadOnlyList<string>> GetRequiredIndexNames { get; init; }
}
