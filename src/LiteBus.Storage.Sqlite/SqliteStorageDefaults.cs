namespace LiteBus.Storage.Sqlite;

/// <summary>
///     The shared SQLite defaults one composition applies to every SQLite storage bridge that does not configure
///     its own connection.
/// </summary>
/// <remarks>
///     <para>
///         Registered once through <c>liteBus.UseSqliteDefaults(...)</c>. A bridge with its own connection factory
///         keeps it and reads only the schema and ambient policies below; a bridge without one builds its stores
///         from <see cref="ConnectionFactory" />. The defaults module owns disposal of a factory it created and
///         leaves an application-supplied factory alone.
///     </para>
/// </remarks>
public sealed class SqliteStorageDefaults
{
    /// <summary>
    ///     Gets the shared connection factory bridges without their own factory build their stores from.
    /// </summary>
    public required SqliteConnectionFactory ConnectionFactory { get; init; }

    /// <summary>
    ///     Gets a value indicating whether bridges that did not disable schema initialization register their
    ///     schema initializers.
    /// </summary>
    public bool EnableSchemaInitialization { get; init; } = true;

    /// <summary>
    ///     Gets the ambient transaction mode a bridge adopts when it enables ambient registration without naming
    ///     a different mode.
    /// </summary>
    public SqliteTransactionalWriteMode AmbientTransactionMode { get; init; } =
        SqliteTransactionalWriteMode.RequireActiveTransaction;

    /// <summary>
    ///     Returns the schema initialization decision that applies to a bridge with the supplied bridge-level flag.
    /// </summary>
    /// <param name="bridgeEnabled">The schema flag the bridge builder carries.</param>
    /// <returns>
    ///     <see langword="true" /> only when both the bridge and these defaults enable schema initialization.
    /// </returns>
    public bool ResolveSchemaInitialization(bool bridgeEnabled)
    {
        return bridgeEnabled && EnableSchemaInitialization;
    }
}
