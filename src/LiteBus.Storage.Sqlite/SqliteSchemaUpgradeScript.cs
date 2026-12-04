using System;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Describes one version-to-version upgrade script shipped with a LiteBus SQLite store component.
/// </summary>
/// <param name="TargetVersion">The schema version produced by the script.</param>
/// <param name="RelativePath">The repository-relative SQL script path.</param>
/// <param name="BuildScript">The function that renders the upgrade SQL batch for one store table.</param>
internal sealed record SqliteSchemaUpgradeScript(
    int TargetVersion,
    string RelativePath,
    Func<ISqliteStoreTableOptions, string> BuildScript);
