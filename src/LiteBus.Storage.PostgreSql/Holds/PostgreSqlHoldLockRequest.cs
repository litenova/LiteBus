using System;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Storage.PostgreSql.Holds;

/// <summary>
///     Describes one PostgreSQL advisory lock acquisition for a pipeline hold key.
/// </summary>
internal sealed record PostgreSqlHoldLockRequest
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="PostgreSqlHoldLockRequest" /> class.
    /// </summary>
    /// <param name="key">The pipeline hold key being acquired.</param>
    /// <param name="key1">The first advisory lock key derived from <paramref name="key" />.</param>
    /// <param name="key2">The second advisory lock key derived from <paramref name="key" />.</param>
    /// <param name="commandText">The advisory lock statement for the key acquisition mode.</param>
    public PostgreSqlHoldLockRequest(HoldKey key, int key1, int key2, string commandText)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandText);

        Key = key;
        Key1 = key1;
        Key2 = key2;
        CommandText = commandText;
    }

    /// <summary>
    ///     Gets the pipeline hold key being acquired.
    /// </summary>
    public HoldKey Key { get; }

    /// <summary>
    ///     Gets the first advisory lock key derived from <see cref="Key" />.
    /// </summary>
    public int Key1 { get; }

    /// <summary>
    ///     Gets the second advisory lock key derived from <see cref="Key" />.
    /// </summary>
    public int Key2 { get; }

    /// <summary>
    ///     Gets the advisory lock statement for the key acquisition mode.
    /// </summary>
    public string CommandText { get; }
}
