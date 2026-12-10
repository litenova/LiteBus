using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Supplies the active SQLite connection and transaction for ambient transactional messaging writes.
/// </summary>
/// <remarks>
///     Applications register a scoped implementation (or use <see cref="SqliteUnitOfWork" />) that opens
///     <c>BEGIN IMMEDIATE</c> and shares the connection and transaction with ADO.NET, Dapper, or EF Core
///     (<c>dbContext.Database.GetDbConnection()</c> and <c>GetDbTransaction()</c>).
/// </remarks>
public interface ISqliteTransactionProvider
{
    /// <summary>
    ///     Attempts to return the active SQLite connection and transaction for the current scope.
    /// </summary>
    /// <param name="connection">
    ///     When this method returns <see langword="true" />, the open connection participating in the unit of work.
    /// </param>
    /// <param name="transaction">
    ///     When this method returns <see langword="true" />, the transaction that should contain messaging writes.
    /// </param>
    /// <returns>
    ///     <see langword="true" /> when an active connection and transaction are available; otherwise,
    ///     <see langword="false" />.
    /// </returns>
    bool TryGetCurrent(
        [NotNullWhen(true)] out SqliteConnection? connection,
        [NotNullWhen(true)] out SqliteTransaction? transaction);
}
