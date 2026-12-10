using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using LiteBus.Storage.Sqlite.Exceptions;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Loads embedded SQLite SQL templates and renders identifier placeholders.
/// </summary>
internal static class SqliteSqlScriptLoader
{
    /// <summary>
    ///     Loads one embedded SQL template and replaces <c>{{TokenName}}</c> placeholders.
    /// </summary>
    /// <param name="assembly">The assembly that embeds the SQL file.</param>
    /// <param name="relativePath">The path relative to the package <c>Sql</c> folder.</param>
    /// <param name="tokens">Placeholder values such as <c>QualifiedTableName</c>.</param>
    /// <returns>The rendered SQL batch.</returns>
    internal static string LoadAndRender(Assembly assembly, string relativePath, IReadOnlyDictionary<string, string> tokens)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentNullException.ThrowIfNull(tokens);

        var template = Load(assembly, relativePath);
        return SqliteSchemaScriptRenderer.Render(template, tokens);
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

        var normalizedPath = relativePath.Replace('/', '.').Replace('\\', '.');
        var resourceName = $"{assembly.GetName().Name}.Sql.{normalizedPath}";

        using var stream = assembly.GetManifestResourceStream(resourceName) ??
                           throw new SqliteStorageConfigurationException(
                               $"Embedded SQL resource '{resourceName}' was not found. " +
                               "Verify the file exists under Sql/ and is included as an EmbeddedResource in the project file.");

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
