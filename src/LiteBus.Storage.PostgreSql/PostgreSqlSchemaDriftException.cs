using System;

namespace LiteBus.Storage.PostgreSql;

/// <summary>
///     Thrown when a LiteBus PostgreSQL store table does not match the schema version expected by the library.
/// </summary>
public sealed class PostgreSqlSchemaDriftException : Exception
{
    /// <summary>
    ///     Creates a <see cref="PostgreSqlSchemaDriftException" /> for <paramref name="component" /> on
    ///     <paramref name="schemaName" />.<paramref name="tableName" />.
    /// </summary>
    /// <param name="component">The LiteBus store component that failed validation.</param>
    /// <param name="schemaName">The PostgreSQL schema name of the validated table.</param>
    /// <param name="tableName">The PostgreSQL table name of the validated table.</param>
    /// <param name="expectedVersion">The schema version expected by the library.</param>
    /// <param name="actualVersion">The schema version recorded in metadata, or <see langword="null" /> when none is recorded.</param>
    /// <param name="details">Additional validation details included in the exception message.</param>
    public PostgreSqlSchemaDriftException(
        string component,
        string schemaName,
        string tableName,
        int expectedVersion,
        int? actualVersion,
        string details)
        : base(BuildMessage(component, schemaName, tableName, expectedVersion, actualVersion, details))
    {
        Component = component;
        SchemaName = schemaName;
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
    ///     PostgreSQL schema name of the validated table.
    /// </summary>
    public string SchemaName { get; }

    /// <summary>
    ///     PostgreSQL table name of the validated table.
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
    ///     Additional validation details from the failed check.
    /// </summary>
    public string Details { get; }

    private static string BuildMessage(
        string component,
        string schemaName,
        string tableName,
        int expectedVersion,
        int? actualVersion,
        string details)
    {
        var versionText = actualVersion.HasValue
            ? $"recorded version {actualVersion.Value}"
            : "no recorded version";

        return
            $"LiteBus PostgreSQL {component} schema drift detected for {schemaName}.{tableName}. " +
            $"Expected schema version {expectedVersion}, but found {versionText}. {details}";
    }
}
