using System;
using System.Globalization;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Storage.UnitTests.Sqlite;

/// <summary>
///     Verifies canonical GUID text encoding and lossless UTC tick encoding used by SQLite stores.
/// </summary>
public sealed class SqliteValueEncodingTests
{
    /// <summary>
    ///     Verifies that a GUID is formatted as a lowercase hyphenated 36-character string.
    /// </summary>
    [Fact]
    public void FormatGuid_uses_canonical_lowercase_D_format()
    {
        var value = new Guid("6F9619FF-8B86-D011-B42D-00C04FC964FF");

        var formatted = SqliteValueEncoding.FormatGuid(value);

        formatted.Should().Be("6f9619ff-8b86-d011-b42d-00c04fc964ff");
        formatted.Should().HaveLength(36);
    }

    /// <summary>
    ///     Verifies that a missing optional GUID formats as <see langword="null" /> and a present one as text.
    /// </summary>
    [Fact]
    public void FormatNullableGuid_handles_null_and_present_values()
    {
        SqliteValueEncoding.FormatNullableGuid(null).Should().BeNull();

        var value = new Guid("AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE");
        SqliteValueEncoding.FormatNullableGuid(value).Should().Be(value.ToString("D", CultureInfo.InvariantCulture));
    }

    /// <summary>
    ///     Verifies that canonical and upper-case GUID text parse back to the same value.
    /// </summary>
    [Fact]
    public void ParseGuid_accepts_canonical_and_uppercase_text()
    {
        var value = new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff");

        SqliteValueEncoding.ParseGuid(value.ToString("D", CultureInfo.InvariantCulture)).Should().Be(value);
        SqliteValueEncoding.ParseGuid(value.ToString("D", CultureInfo.InvariantCulture).ToUpperInvariant())
            .Should().Be(value);
    }

    /// <summary>
    ///     Verifies that blank or malformed GUID text is rejected.
    /// </summary>
    [Fact]
    public void ParseGuid_rejects_blank_and_malformed_text()
    {
        var blank = () => SqliteValueEncoding.ParseGuid("   ");
        blank.Should().Throw<ArgumentException>();

        var malformed = () => SqliteValueEncoding.ParseGuid("not-a-guid");
        malformed.Should().Throw<FormatException>();
    }

    /// <summary>
    ///     Verifies that timestamp ticks are read in UTC even when the caller supplies an offset.
    /// </summary>
    [Fact]
    public void ToUtcTicks_encodes_the_UTC_instant()
    {
        var value = new DateTimeOffset(2026, 11, 29, 14, 30, 0, TimeSpan.FromHours(2));

        SqliteValueEncoding.ToUtcTicks(value).Should().Be(value.UtcTicks);
        SqliteValueEncoding.ToUtcTicks(value).Should().Be(value.UtcDateTime.Ticks);
    }

    /// <summary>
    ///     Verifies that UTC ticks round-trip exactly, including sub-second precision.
    /// </summary>
    [Fact]
    public void FromUtcTicks_round_trips_a_timestamp_through_UTC()
    {
        const long ticks = 638000000000000001;

        var decoded = SqliteValueEncoding.FromUtcTicks(ticks);

        decoded.Offset.Should().Be(TimeSpan.Zero);
        decoded.UtcTicks.Should().Be(ticks);
        SqliteValueEncoding.ToUtcTicks(decoded).Should().Be(ticks);
    }

    /// <summary>
    ///     Verifies that optional timestamps round-trip through nullable UTC ticks.
    /// </summary>
    [Fact]
    public void Nullable_UTC_tick_helpers_preserve_absence_and_value()
    {
        DateTimeOffset? missing = null;
        SqliteValueEncoding.ToNullableUtcTicks(missing).Should().BeNull();
        SqliteValueEncoding.FromNullableUtcTicks(null).Should().BeNull();

        var value = new DateTimeOffset(638000000000000123L, TimeSpan.Zero);
        var encoded = SqliteValueEncoding.ToNullableUtcTicks(value);
        encoded.Should().Be(value.UtcTicks);

        var decoded = SqliteValueEncoding.FromNullableUtcTicks(encoded);
        decoded.Should().NotBeNull();
        decoded!.Value.UtcTicks.Should().Be(value.UtcTicks);
        decoded.Value.Offset.Should().Be(TimeSpan.Zero);
    }

    /// <summary>
    ///     Verifies that a timestamp expressed in a non-UTC offset decodes to the same instant in UTC.
    /// </summary>
    [Fact]
    public void UTC_tick_round_trip_normalizes_the_offset()
    {
        var value = new DateTimeOffset(2026, 1, 2, 3, 4, 5, 123, TimeSpan.FromHours(-5));

        var decoded = SqliteValueEncoding.FromUtcTicks(SqliteValueEncoding.ToUtcTicks(value));

        decoded.Should().Be(value);
        decoded.Offset.Should().Be(TimeSpan.Zero);
    }
}
