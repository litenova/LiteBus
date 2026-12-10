using System;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Thrown when a LiteBus SQLite store table does not match the schema version expected by the library.
/// </summary>
public sealed class SqliteSchemaDriftException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteSchemaDriftException" /> class.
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
    ///     Gets the LiteBus store component that failed validation.
    /// </summary>
    public string Component { get; }

    /// <summary>
    ///     Gets the SQLite table name of the validated table.
    /// </summary>
    public string TableName { get; }

    /// <summary>
    ///     Gets the schema version expected by the library.
    /// </summary>
    public int ExpectedVersion { get; }

    /// <summary>
    ///     Gets the schema version recorded in metadata, if any.
    /// </summary>
    public int? ActualVersion { get; }

    /// <summary>
    ///     Gets additional validation details.
    /// </summary>
    public string Details { get; }

    /// <summary>
    ///     Builds the exception message describing the detected schema drift.
    /// </summary>
    /// <param name="component">The LiteBus store component.</param>
    /// <param name="tableName">The SQLite table name.</param>
    /// <param name="expectedVersion">The expected schema version.</param>
    /// <param name="actualVersion">The recorded schema version, if any.</param>
    /// <param name="details">Additional validation details.</param>
    /// <returns>The formatted exception message.</returns>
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
