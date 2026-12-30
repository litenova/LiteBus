using System;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Thrown when a LiteBus SQLite store table does not match the schema version expected by the library.
/// </summary>
public sealed class SqliteSchemaDriftException : Exception
{
    /// <summary>
    ///     Creates a drift exception that names the table and both schema versions.
    /// </summary>
    /// <param name="component">The LiteBus store component that failed validation.</param>
    /// <param name="tableName">The SQLite table name of the validated table.</param>
    /// <param name="expectedVersion">The schema version expected by the library.</param>
    /// <param name="actualVersion">The schema version recorded in metadata, if any.</param>
    /// <param name="details">Additional validation details.</param>
    public SqliteSchemaDriftException(
        string component,
        string tableName,
        int expectedVersion,
        int? actualVersion,
        string details)
        : base(BuildMessage(component, tableName, expectedVersion, actualVersion, details))
    {
        Component = component;
        TableName = tableName;
        ExpectedVersion = expectedVersion;
        ActualVersion = actualVersion;
        Details = details;
    }

    /// <summary>
    ///     LiteBus store component that failed validation.
    /// </summary>
    public string Component { get; }

    /// <summary>
    ///     SQLite table name of the validated table.
    /// </summary>
    public string TableName { get; }

    /// <summary>
    ///     Schema version expected by the library.
    /// </summary>
    public int ExpectedVersion { get; }

    /// <summary>
    ///     Schema version recorded in metadata, or <see langword="null" /> when none is recorded.
    /// </summary>
    public int? ActualVersion { get; }

    /// <summary>
    ///     Additional validation details supplied by the schema validator.
    /// </summary>
    public string Details { get; }

    private static string BuildMessage(
        string component,
        string tableName,
        int expectedVersion,
        int? actualVersion,
        string details)
    {
        var versionText = actualVersion.HasValue
            ? $"recorded version {actualVersion.Value}"
            : "no recorded version";

        return
            $"LiteBus SQLite {component} schema drift detected for {tableName}. " +
            $"Expected schema version {expectedVersion}, but found {versionText}. {details}";
    }
}
