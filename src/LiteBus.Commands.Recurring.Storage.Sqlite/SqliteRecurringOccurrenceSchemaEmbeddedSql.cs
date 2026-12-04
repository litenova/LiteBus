namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Embedded resource names for recurring occurrence SQLite schema SQL templates.
/// </summary>
internal static class SqliteRecurringOccurrenceSchemaEmbeddedSql
{
    /// <summary>
    ///     The embedded resource path for the current recurring occurrence create script.
    /// </summary>
    internal const string V1Create = "recurring/v1/occurrences_create.sql";

    /// <summary>
    ///     The embedded resource path for the version 1 recurring occurrence index ensure script.
    /// </summary>
    internal const string V1EnsureIndexes = "recurring/v1/occurrences_ensure_indexes.sql";
}
