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

    internal static string Load(Assembly assembly, string relativePath)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        return SqliteSqlScriptLoader.Load(assembly, relativePath);
    }
}
