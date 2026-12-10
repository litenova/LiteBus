using Npgsql;

namespace LiteBus.Storage.PostgreSql;

/// <summary>
///     The shared PostgreSQL defaults one composition applies to every PostgreSQL storage bridge that does not
///     configure its own data source.
/// </summary>
/// <remarks>
///     <para>
///         Registered once through <c>liteBus.UsePostgreSqlDefaults(...)</c>. A bridge with its own data source
///         keeps it and reads only the schema and ambient policies below; a bridge without one builds its stores
///         from <see cref="DataSource" />. The defaults module owns disposal of a data source it created and
///         leaves an application-supplied data source alone.
///     </para>
/// </remarks>
public sealed class PostgreSqlStorageDefaults
{
    /// <summary>
    ///     Gets the shared data source bridges without their own data source build their stores from.
    /// </summary>
    public required NpgsqlDataSource DataSource { get; init; }

    /// <summary>
    ///     Gets a value indicating whether bridges that did not disable schema initialization register their
    ///     schema initializers.
    /// </summary>
    public bool EnableSchemaInitialization { get; init; } = true;

    /// <summary>
    ///     Gets the ambient transaction mode a bridge adopts when it enables ambient registration without naming
    ///     a different mode.
    /// </summary>
    public TransactionalWriteMode AmbientTransactionMode { get; init; } =
        TransactionalWriteMode.RequireActiveTransaction;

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
