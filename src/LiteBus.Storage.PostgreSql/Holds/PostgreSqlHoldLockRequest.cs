using System;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Storage.PostgreSql.Holds;

/// <summary>
///     Describes one PostgreSQL advisory lock acquisition for a pipeline hold key.
/// </summary>
internal sealed record PostgreSqlHoldLockRequest
{
    public PostgreSqlHoldLockRequest(HoldKey key, int key1, int key2, string commandText)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandText);

        Key = key;
        Key1 = key1;
        Key2 = key2;
        CommandText = commandText;
    }

    public HoldKey Key { get; }

    public int Key1 { get; }

    public int Key2 { get; }

    public string CommandText { get; }
}
