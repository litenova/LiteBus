using System;
using System.Collections.Generic;
using LiteBus.Messaging.Abstractions;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Turns a SQLite unique or primary-key constraint violation (<c>SQLITE_CONSTRAINT_UNIQUE</c> 2067 or
///     <c>SQLITE_CONSTRAINT_PRIMARYKEY</c> 1555) into a denial <see cref="Refusal" />.
/// </summary>
public sealed class SqliteConstraintRefusalClassifier : IFaultRefusalClassifier
{
    /// <summary>
    ///     The primary SQLite error code for constraint violations (<c>SQLITE_CONSTRAINT</c>).
    /// </summary>
    private const int SqliteConstraint = 19;

    /// <summary>
    ///     The extended SQLite error code for primary-key constraint violations (<c>SQLITE_CONSTRAINT_PRIMARYKEY</c>).
    /// </summary>
    private const int SqliteConstraintPrimaryKey = 1555;

    /// <summary>
    ///     The extended SQLite error code for unique constraint violations (<c>SQLITE_CONSTRAINT_UNIQUE</c>).
    /// </summary>
    private const int SqliteConstraintUnique = 2067;

    /// <summary>
    ///     Constraint or column-set fragments mapped to refusal codes (ordinal case-insensitive match against
    ///     SQLite's error message, such as <c>"table_name.column_name"</c> or <c>"ix_unique_name"</c>).
    /// </summary>
    private readonly Dictionary<string, string> _constraintCodes;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteConstraintRefusalClassifier" /> class.
    /// </summary>
    /// <param name="constraintCodes">
    ///     The constraint or table-column fragments mapped to the refusal code reported when SQLite raises a unique or
    ///     primary-key violation matching that fragment.
    /// </param>
    public SqliteConstraintRefusalClassifier(IReadOnlyDictionary<string, string> constraintCodes)
    {
        ArgumentNullException.ThrowIfNull(constraintCodes);
        _constraintCodes = new Dictionary<string, string>(constraintCodes, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteConstraintRefusalClassifier" /> class.
    /// </summary>
    /// <param name="options">The options carrying the constraint fragments to recognize.</param>
    public SqliteConstraintRefusalClassifier(Options options)
        : this(ResolveConstraintCodes(options))
    {
    }

    /// <inheritdoc />
    public bool TryClassify(Exception exception, out Refusal refusal)
    {
        ArgumentNullException.ThrowIfNull(exception);

        refusal = default;

        foreach (var current in EnumerateExceptions(exception))
        {
            if (current is not SqliteException sqlite || !IsUniqueOrPrimaryKeyViolation(sqlite))
            {
                continue;
            }

            foreach (var (fragment, code) in _constraintCodes)
            {
                if (sqlite.Message.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                {
                    refusal = Refusal.Denied(
                        $"The operation conflicts with existing data (constraint '{fragment}').",
                        code);
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    ///     Returns <see langword="true" /> when the SQLite exception is a unique or primary-key constraint failure.
    /// </summary>
    /// <param name="exception">The SQLite exception.</param>
    /// <returns><see langword="true" /> for unique/PK constraint failures; otherwise <see langword="false" />.</returns>
    private static bool IsUniqueOrPrimaryKeyViolation(SqliteException exception)
    {
        return exception.SqliteExtendedErrorCode is SqliteConstraintUnique or SqliteConstraintPrimaryKey ||
               (exception.SqliteErrorCode == SqliteConstraint &&
                (exception.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase) ||
                 exception.Message.Contains("PRIMARY KEY constraint failed", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    ///     Enumerates an exception, its inner exceptions, and every exception in an <see cref="AggregateException" />.
    /// </summary>
    /// <param name="exception">The root exception.</param>
    /// <returns>All reachable exceptions.</returns>
    private static IEnumerable<Exception> EnumerateExceptions(Exception exception)
    {
        var pending = new Stack<Exception>();
        pending.Push(exception);

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            yield return current;

            if (current is AggregateException aggregate)
            {
                for (var index = aggregate.InnerExceptions.Count - 1; index >= 0; index--)
                {
                    pending.Push(aggregate.InnerExceptions[index]);
                }
            }
            else if (current.InnerException is { } inner)
            {
                pending.Push(inner);
            }
        }
    }

    /// <summary>
    ///     Extracts the constraint map from <paramref name="options" />.
    /// </summary>
    /// <param name="options">The classifier options.</param>
    /// <returns>The constraint-to-refusal dictionary.</returns>
    private static IReadOnlyDictionary<string, string> ResolveConstraintCodes(Options options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.ConstraintCodes;
    }

    /// <summary>
    ///     The constraint fragments a <see cref="SqliteConstraintRefusalClassifier" /> recognizes.
    /// </summary>
    /// <param name="ConstraintCodes">
    ///     Constraint or <c>table.column</c> fragments mapped to the refusal code returned on violation.
    /// </param>
    public sealed record Options(IReadOnlyDictionary<string, string> ConstraintCodes);
}
