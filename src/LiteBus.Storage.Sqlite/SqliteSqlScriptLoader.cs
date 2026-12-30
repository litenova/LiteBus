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
    internal static string LoadAndRender(Assembly assembly, string relativePath, IReadOnlyDictionary<string, string> tokens)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentNullException.ThrowIfNull(tokens);

        var template = Load(assembly, relativePath);
        return SqliteSchemaScriptRenderer.Render(template, tokens);
    }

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
