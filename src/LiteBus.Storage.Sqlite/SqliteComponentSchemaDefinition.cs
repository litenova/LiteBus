using System;
using System.Collections.Generic;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Describes the SQL scripts and version metadata for one LiteBus SQLite store component.
/// </summary>
internal sealed class SqliteComponentSchemaDefinition
{
    /// <summary>
    ///     Gets the component name stored in schema metadata.
    /// </summary>
    public required string Component { get; init; }

    /// <summary>
    ///     Gets the schema version implemented by this package release.
    /// </summary>
    public required int CurrentSchemaVersion { get; init; }

    /// <summary>
    ///     Gets the ordered column groups introduced by each schema version.
    /// </summary>
    public required IReadOnlyList<IReadOnlyList<string>> VersionColumnSets { get; init; }

    /// <summary>
    ///     Gets the upgrade scripts that bring older tables to newer schema versions.
    /// </summary>
    public IReadOnlyList<SqliteSchemaUpgradeScript> UpgradeScripts { get; init; } = [];

    /// <summary>
    ///     Gets the SQLite declared types required for columns whose type is part of the current schema contract.
    /// </summary>
    public required IReadOnlyDictionary<string, string> RequiredColumnDataTypes { get; init; }

    /// <summary>
    ///     Gets the canonical SQL files shipped with the component package.
    /// </summary>
    public required IReadOnlyList<SqliteSchemaSqlFile> SqlFiles { get; init; }

    /// <summary>
    ///     Gets the function that builds the baseline create script containing the current new-install shape.
    /// </summary>
    public required Func<ISqliteStoreTableOptions, string> BuildBaselineCreateScript { get; init; }

    /// <summary>
    ///     Gets the function that ensures indexes exist for the current schema version.
    /// </summary>
    public required Func<ISqliteStoreTableOptions, string> BuildEnsureIndexesScript { get; init; }

    /// <summary>
    ///     Gets the function that builds the baseline create script containing the current new-install shape.
    /// </summary>
    public required Func<ISqliteStoreTableOptions, string> BuildCreateScript { get; init; }

    /// <summary>
    ///     Gets the function that returns index names required for the current schema version.
    /// </summary>
    public required Func<ISqliteStoreTableOptions, IReadOnlyList<string>> GetRequiredIndexNames { get; init; }
}
