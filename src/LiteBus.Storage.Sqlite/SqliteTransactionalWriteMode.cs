namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Controls how scoped transactional inbox and outbox writers behave when no ambient SQLite transaction is
///     active.
/// </summary>
public enum SqliteTransactionalWriteMode
{
    /// <summary>
    ///     Throws when <see cref="ISqliteTransactionProvider.TryGetCurrent" /> returns <see langword="false" />.
    ///     This is the default for SQLite ambient registration.
    /// </summary>
    RequireActiveTransaction = 0,

    /// <summary>
    ///     Falls back to the singleton auto-commit store when no ambient transaction is active. Intended for development
    ///     and tests only; do not use in production command handlers that require atomic domain and messaging writes.
    /// </summary>
    AllowImmediateCommit = 1
}
