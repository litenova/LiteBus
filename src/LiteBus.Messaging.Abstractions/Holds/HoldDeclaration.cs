using System;
using System.Collections.Generic;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Declares the concurrency holds a message acquires before its handler reads state and releases after the unit of work finishes.
/// </summary>
/// <remarks>
///     Two declarations are equal when they agree on <see cref="IsNone" />, the hold kind the factory created, <see cref="Patience" />,
///     and <see cref="ConflictRefusalCode" />. The <see cref="KeysSelector" /> delegate is excluded from equality because each
///     factory call allocates a fresh wrapper delegate, so identical repeated declarations would otherwise never compare equal and
///     would fail composition conflict detection instead of being treated as a no-op repeat.
/// </remarks>
public sealed record HoldDeclaration
{
    /// <summary>
    ///     The default maximum time a hold acquisition waits before failing with a conflict refusal.
    /// </summary>
    public static readonly TimeSpan DefaultPatience = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     The default refusal code reported when a hold cannot be acquired within <see cref="Patience" />.
    /// </summary>
    public const string DefaultConflictRefusalCode = "litebus.hold.conflict";

    /// <summary>
    ///     The empty key selector returned by <see cref="None" />.
    /// </summary>
    private static readonly Func<object, IReadOnlyList<HoldKey>> EmptySelector = static _ => [];

    /// <summary>
    ///     The backing field for <see cref="Patience" />.
    /// </summary>
    private readonly TimeSpan _patience;

    /// <summary>
    ///     The backing field for <see cref="ConflictRefusalCode" />.
    /// </summary>
    private readonly string _conflictRefusalCode = DefaultConflictRefusalCode;

    /// <summary>
    ///     The single-key hold mode the creating factory requested, or <see langword="null" /> for <see cref="None" /> and <see cref="Multiple{TMessage}" />.
    /// </summary>
    private readonly HoldMode? _holdMode;

    /// <summary>
    ///     Indicates whether the creating factory was <see cref="Multiple{TMessage}" />.
    /// </summary>
    private readonly bool _isMultiple;

    /// <summary>
    ///     Initializes a new instance of the <see cref="HoldDeclaration" /> class.
    /// </summary>
    /// <param name="keysSelector">Projects the hold keys from a mediated message instance.</param>
    /// <param name="isNone">Indicates whether this declaration acquires no holds.</param>
    /// <param name="holdMode">The single-key hold mode, or <see langword="null" /> when the declaration is not a single-key declaration.</param>
    /// <param name="isMultiple">Indicates whether this declaration acquires multiple holds from one selector.</param>
    /// <param name="patience">The maximum time to wait for hold acquisition.</param>
    /// <param name="conflictRefusalCode">The refusal code emitted when acquisition times out.</param>
    private HoldDeclaration(
        Func<object, IReadOnlyList<HoldKey>> keysSelector,
        bool isNone,
        HoldMode? holdMode,
        bool isMultiple,
        TimeSpan patience,
        string conflictRefusalCode)
    {
        ArgumentNullException.ThrowIfNull(keysSelector);

        KeysSelector = keysSelector;
        IsNone = isNone;
        _holdMode = holdMode;
        _isMultiple = isMultiple;
        Patience = patience;
        ConflictRefusalCode = conflictRefusalCode;
    }

    /// <summary>
    ///     Gets the selector that computes the requested hold keys for a mediated message.
    /// </summary>
    public Func<object, IReadOnlyList<HoldKey>> KeysSelector { get; }

    /// <summary>
    ///     Gets a value indicating whether this declaration acquires no holds.
    /// </summary>
    public bool IsNone { get; }

    /// <summary>
    ///     Gets the maximum time to wait for hold acquisition before refusing with conflict.
    /// </summary>
    public TimeSpan Patience
    {
        get => _patience;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _patience = value;
        }
    }

    /// <summary>
    ///     Gets the refusal code reported when acquisition times out.
    /// </summary>
    public string ConflictRefusalCode
    {
        get => _conflictRefusalCode;
        init
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            _conflictRefusalCode = value;
        }
    }

    /// <summary>
    ///     Creates a declaration that acquires no holds.
    /// </summary>
    /// <returns>An empty hold declaration.</returns>
    public static HoldDeclaration None()
    {
        return new HoldDeclaration(EmptySelector, true, null, false, DefaultPatience, DefaultConflictRefusalCode);
    }

    /// <summary>
    ///     Creates a declaration acquiring one <see cref="HoldMode.Shared" /> hold derived from the message.
    /// </summary>
    /// <typeparam name="TMessage">The message type read by <paramref name="key" />.</typeparam>
    /// <param name="key">Projects the hold key from the message.</param>
    /// <param name="patience">Optional maximum wait duration; defaults to <see cref="DefaultPatience" />.</param>
    /// <param name="conflictRefusalCode">Optional refusal code; defaults to <see cref="DefaultConflictRefusalCode" />.</param>
    /// <returns>A shared hold declaration.</returns>
    public static HoldDeclaration Shared<TMessage>(
        Func<TMessage, string> key,
        TimeSpan? patience = null,
        string? conflictRefusalCode = null)
        where TMessage : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        return new HoldDeclaration(
            message => [new HoldKey(key((TMessage) message), HoldMode.Shared)],
            false,
            HoldMode.Shared,
            false,
            patience ?? DefaultPatience,
            conflictRefusalCode ?? DefaultConflictRefusalCode);
    }

    /// <summary>
    ///     Creates a declaration acquiring one <see cref="HoldMode.Exclusive" /> hold derived from the message.
    /// </summary>
    /// <typeparam name="TMessage">The message type read by <paramref name="key" />.</typeparam>
    /// <param name="key">Projects the hold key from the message.</param>
    /// <param name="patience">Optional maximum wait duration; defaults to <see cref="DefaultPatience" />.</param>
    /// <param name="conflictRefusalCode">Optional refusal code; defaults to <see cref="DefaultConflictRefusalCode" />.</param>
    /// <returns>An exclusive hold declaration.</returns>
    public static HoldDeclaration Exclusive<TMessage>(
        Func<TMessage, string> key,
        TimeSpan? patience = null,
        string? conflictRefusalCode = null)
        where TMessage : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        return new HoldDeclaration(
            message => [new HoldKey(key((TMessage) message), HoldMode.Exclusive)],
            false,
            HoldMode.Exclusive,
            false,
            patience ?? DefaultPatience,
            conflictRefusalCode ?? DefaultConflictRefusalCode);
    }

    /// <summary>
    ///     Creates a declaration acquiring multiple holds derived from the message.
    /// </summary>
    /// <typeparam name="TMessage">The message type read by <paramref name="keys" />.</typeparam>
    /// <param name="keys">Projects the hold keys from the message.</param>
    /// <param name="patience">Optional maximum wait duration; defaults to <see cref="DefaultPatience" />.</param>
    /// <param name="conflictRefusalCode">Optional refusal code; defaults to <see cref="DefaultConflictRefusalCode" />.</param>
    /// <returns>A multi-key hold declaration.</returns>
    public static HoldDeclaration Multiple<TMessage>(
        Func<TMessage, IReadOnlyList<HoldKey>> keys,
        TimeSpan? patience = null,
        string? conflictRefusalCode = null)
        where TMessage : notnull
    {
        ArgumentNullException.ThrowIfNull(keys);
        return new HoldDeclaration(
            message => keys((TMessage) message),
            false,
            null,
            true,
            patience ?? DefaultPatience,
            conflictRefusalCode ?? DefaultConflictRefusalCode);
    }

    /// <summary>
    ///     Determines whether this declaration equals another declaration.
    /// </summary>
    /// <param name="other">The declaration to compare with this declaration.</param>
    /// <returns>
    ///     <see langword="true" /> when both agree on <see cref="IsNone" />, the creating factory kind, <see cref="Patience" />,
    ///     and <see cref="ConflictRefusalCode" />. The <see cref="KeysSelector" /> delegate is not compared.
    /// </returns>
    public bool Equals(HoldDeclaration? other)
    {
        return other is not null
            && IsNone == other.IsNone
            && _holdMode == other._holdMode
            && _isMultiple == other._isMultiple
            && Patience == other.Patience
            && string.Equals(ConflictRefusalCode, other.ConflictRefusalCode, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();

        hash.Add(IsNone);
        hash.Add(_holdMode);
        hash.Add(_isMultiple);
        hash.Add(Patience);
        hash.Add(ConflictRefusalCode);

        return hash.ToHashCode();
    }
}
