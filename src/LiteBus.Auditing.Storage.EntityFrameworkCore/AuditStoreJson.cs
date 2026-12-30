using System;
using LiteBus.Auditing.Abstractions;
using System.Collections.Generic;
using System.Text.Json;

namespace LiteBus.Auditing.Storage.EntityFrameworkCore;

/// <summary>
///     Serializes the JSON columns of the audit tables with deterministic key order.
/// </summary>
internal static class AuditStoreJson
{
    internal const string StagedAtPropertyName = "StagedAt";

    private static readonly JsonSerializerOptions SerializerOptions = new();

    internal static string SerializeAttributes(IReadOnlyDictionary<string, string>? attributes)
    {
        return SerializeStringMap(attributes);
    }

    internal static Dictionary<string, string> DeserializeAttributes(string? json)
    {
        return DeserializeStringMap(json);
    }

    internal static string SerializeProperties(IReadOnlyDictionary<string, string> properties)
    {
        ArgumentNullException.ThrowIfNull(properties);

        return SerializeStringMap(properties);
    }

    internal static Dictionary<string, string> DeserializeProperties(string? json)
    {
        return DeserializeStringMap(json);
    }

    internal static string SerializeSignatures(IReadOnlyList<AuditCheckpointSignature>? signatures)
    {
        if (signatures is null || signatures.Count == 0)
        {
            return "[]";
        }

        return JsonSerializer.Serialize(signatures, SerializerOptions);
    }

    internal static IReadOnlyList<AuditCheckpointSignature> DeserializeSignatures(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<AuditCheckpointSignature>>(json, SerializerOptions) ?? [];
    }

    private static string SerializeStringMap(IReadOnlyDictionary<string, string>? values)
    {
        if (values is null || values.Count == 0)
        {
            return "{}";
        }

        var sorted = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (var pair in values)
        {
            sorted[pair.Key] = pair.Value;
        }

        return JsonSerializer.Serialize(sorted, SerializerOptions);
    }

    private static Dictionary<string, string> DeserializeStringMap(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        return JsonSerializer.Deserialize<Dictionary<string, string>>(json, SerializerOptions)
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }
}
