using System;
using Npgsql;
using NpgsqlTypes;

namespace LiteBus.Storage.PostgreSql.Stores;

/// <summary>
///     Shared Npgsql parameter helpers for PostgreSQL storage adapters.
/// </summary>
internal static class PostgreSqlParameterExtensions
{
    internal static void AddUuidArrayParameter(NpgsqlCommand command, string name, Guid[] values)
    {
        command.Parameters.Add(new NpgsqlParameter(name, NpgsqlDbType.Array | NpgsqlDbType.Uuid)
        {
            Value = values
        });
    }

    internal static void AddTextArrayParameter(NpgsqlCommand command, string name, string?[] values)
    {
        command.Parameters.Add(new NpgsqlParameter(name, NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = values
        });
    }
}
