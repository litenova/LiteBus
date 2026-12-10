using System;
using System.Globalization;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Canonical value encoding helpers shared across LiteBus SQLite stores (UTC ticks for timestamps and canonical
///     lowercase <c>D</c>-format strings for <see cref="Guid" /> values).
/// </summary>
public static class SqliteValueEncoding
{
    /// <summary>
    ///     Encodes a <see cref="DateTimeOffset" /> as UTC ticks for exact integer ordering and comparison in SQLite.
    /// </summary>
    /// <param name="value">The timestamp to encode.</param>
    /// <returns>The UTC ticks value.</returns>
    public static long ToUtcTicks(DateTimeOffset value)
    {
        return value.UtcTicks;
    }

    /// <summary>
    ///     Encodes a nullable <see cref="DateTimeOffset" /> as nullable UTC ticks.
    /// </summary>
    /// <param name="value">The optional timestamp to encode.</param>
    /// <returns>The UTC ticks value, or <see langword="null" />.</returns>
    public static long? ToNullableUtcTicks(DateTimeOffset? value)
    {
        return value?.UtcTicks;
    }

    /// <summary>
    ///     Decodes UTC ticks back into a UTC <see cref="DateTimeOffset" />.
    /// </summary>
    /// <param name="ticks">The stored UTC ticks.</param>
    /// <returns>The decoded <see cref="DateTimeOffset" /> in UTC.</returns>
    public static DateTimeOffset FromUtcTicks(long ticks)
    {
        return new DateTimeOffset(ticks, TimeSpan.Zero);
    }

    /// <summary>
    ///     Decodes nullable UTC ticks back into an optional UTC <see cref="DateTimeOffset" />.
    /// </summary>
    /// <param name="ticks">The optional stored UTC ticks.</param>
    /// <returns>The decoded <see cref="DateTimeOffset" />, or <see langword="null" />.</returns>
    public static DateTimeOffset? FromNullableUtcTicks(long? ticks)
    {
        return ticks.HasValue ? new DateTimeOffset(ticks.Value, TimeSpan.Zero) : null;
    }

    /// <summary>
    ///     Formats a <see cref="Guid" /> as canonical lowercase 36-character text (<c>"D"</c>).
    /// </summary>
    /// <param name="value">The identifier to format.</param>
    /// <returns>The lowercase hyphenated UUID string.</returns>
    public static string FormatGuid(Guid value)
    {
        return value.ToString("D", CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Formats an optional <see cref="Guid" /> as canonical lowercase text or <see langword="null" />.
    /// </summary>
    /// <param name="value">The optional identifier to format.</param>
    /// <returns>The lowercase hyphenated UUID string, or <see langword="null" />.</returns>
    public static string? FormatNullableGuid(Guid? value)
    {
        return value?.ToString("D", CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Parses a <see cref="Guid" /> stored as text.
    /// </summary>
    /// <param name="value">The stored UUID string.</param>
    /// <returns>The parsed <see cref="Guid" />.</returns>
    public static Guid ParseGuid(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return Guid.Parse(value);
    }
}
