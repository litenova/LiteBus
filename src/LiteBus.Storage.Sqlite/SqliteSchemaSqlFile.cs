namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Describes one canonical SQL file shipped with a LiteBus SQLite package.
/// </summary>
/// <param name="RelativePath">
///     The repository-relative path, for example <c>src/LiteBus.Outbox.Storage.Sqlite/Sql/outbox/v1/create.sql</c>.
/// </param>
/// <param name="Purpose">A short description of when to run the script in a migration pipeline.</param>
public sealed record SqliteSchemaSqlFile(string RelativePath, string Purpose);
