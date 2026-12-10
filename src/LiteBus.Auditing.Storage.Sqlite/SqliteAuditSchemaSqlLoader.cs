using System;
using System.Collections.Generic;
using System.Reflection;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Loads embedded audit SQL templates and renders identifier placeholders.
/// </summary>
internal static class SqliteAuditSchemaSqlLoader
{
    /// <summary>
    ///     Loads one embedded SQL template and replaces <c>{{TokenName}}</c> placeholders.
    /// </summary>
    /// <param name="assembly">The assembly that embeds the SQL file.</param>
    /// <param name="relativePath">
    ///     The path relative to the package <c>Sql</c> folder, for example <c>audit/v1/create.sql</c>.
    /// </param>
    /// <param name="tokens">Placeholder values such as <c>QualifiedRecordsTableName</c>.</param>
    /// <returns>The rendered SQL batch with trailing whitespace removed.</returns>
    internal static string LoadAndRender(
        Assembly assembly,
        string relativePath,
        IReadOnlyDictionary<string, string> tokens)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentNullException.ThrowIfNull(tokens);

        return SqliteSqlScriptLoader.LoadAndRender(assembly, relativePath, tokens);
    }

    /// <summary>
    ///     Loads one embedded SQL template without token replacement.
    /// </summary>
    /// <param name="assembly">The assembly that embeds the SQL file.</param>
    /// <param name="relativePath">The path relative to the package <c>Sql</c> folder.</param>
    /// <returns>The raw SQL template text.</returns>
    internal static string Load(Assembly assembly, string relativePath)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        return SqliteSqlScriptLoader.Load(assembly, relativePath);
    }
}
