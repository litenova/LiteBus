using System;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Registers the SQLite audit store through <see cref="AuditingModuleBuilder" />.
/// </summary>
public static class AuditingModuleBuilderSqliteExtensions
{
    /// <summary>
    ///     Stores audit records as SQLite rows, with the hash chain when the auditing module enables it.
    /// </summary>
    /// <param name="builder">The auditing module builder.</param>
    /// <param name="configure">The SQLite audit store configuration action.</param>
    /// <returns>The auditing module builder for chaining.</returns>
    /// <remarks>
    ///     <para>
    ///         The store records its open-generic trail and chain store, which the auditing module closes over the
    ///         configured document type, with <see cref="SqliteAuditRecord" /> mapped by
    ///         <see cref="SqliteAuditRecordMapper" />, segmented by <see cref="SqliteAuditRecordSegmenter" />, and
    ///         canonicalized by <see cref="SqliteAuditRecordCanonicalizer" /> unless the chain configuration names its
    ///         own. An explicit <c>StoreAs</c> or <c>SegmentBy</c> call always wins over these defaults.
    ///     </para>
    ///     <para>
    ///         The connection factory and the table names live on <see cref="SqliteAuditModule" />, registered as a
    ///         child of the auditing module carrying the settings from <paramref name="configure" />. Staging joins
    ///         the ambient business transaction through
    ///         <see cref="LiteBus.Storage.Sqlite.ISqliteTransactionProvider" /> when the application registers one,
    ///         so captured records commit or roll back with the handler change.
    ///     </para>
    ///     <para>
    ///         Calling this twice records the store once; only the first configuration action runs.
    ///     </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="configure" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="LiteBusConfigurationException">Another audit store is already registered.</exception>
    public static AuditingModuleBuilder UseSqliteStore(
        this AuditingModuleBuilder builder,
        Action<SqliteAuditModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var options = builder.Options;

        if (options.TrailType is not null ||
            options.ChainStoreType is not null ||
            options.StoreCapabilities is not null)
        {
            if (options.TrailType == typeof(SqliteAuditTrail<>) &&
                options.ChainStoreType == typeof(SqliteAuditChainStore<>))
            {
                return builder;
            }

            throw new LiteBusConfigurationException(
                $"An audit store is already registered (trail '{options.TrailType?.FullName}', " +
                $"chain store '{options.ChainStoreType?.FullName}'). Registering the SQLite audit store " +
                "conflicts with it. Register one audit store per composition.");
        }

        options.TrailType = typeof(SqliteAuditTrail<>);
        options.ChainStoreType = typeof(SqliteAuditChainStore<>);
        options.StoreCapabilities = new AuditStoreCapabilities(JoinsBusinessTransaction: true);
        options.StoreDefaultDocumentType = typeof(SqliteAuditRecord);
        options.StoreDefaultMapperType = typeof(SqliteAuditRecordMapper);
        options.StoreDefaultSegmenterType = typeof(SqliteAuditRecordSegmenter);
        options.StoreDefaultCanonicalizerType = typeof(SqliteAuditRecordCanonicalizer);

        builder.RegisterChildModule(new SqliteAuditModule(configure));

        return builder;
    }
}
