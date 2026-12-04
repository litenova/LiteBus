namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Controls the SQLite <c>synchronous</c> pragma applied to opened connections.
/// </summary>
public enum SqliteSynchronousMode
{
    /// <summary>
    ///     Syncs at critical moments only (<c>NORMAL</c>), safe and fast in <c>WAL</c> mode.
    /// </summary>
    Normal = 0,

    /// <summary>
    ///     Syncs at every commit boundary (<c>FULL</c>).
    /// </summary>
    Full = 1,

    /// <summary>
    ///     Extra durability across directory syncs (<c>EXTRA</c>).
    /// </summary>
    Extra = 2,

    /// <summary>
    ///     No OS file syncing (<c>OFF</c>). Intended for disposable tests only.
    /// </summary>
    Off = 3
}
