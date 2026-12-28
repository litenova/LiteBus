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
    private const int SqliteConstraint = 19;

    private const int SqliteConstraintPrimaryKey = 1555;

    private const int SqliteConstraintUnique = 2067;

    private readonly Dictionary<string, string> _constraintCodes;

    /// <summary>
    ///     Creates a classifier from constraint fragments and their refusal codes.
    /// </summary>
    /// <param name="constraintCodes">
    ///     Constraint or table-column fragments mapped to the refusal code reported when SQLite raises a matching
    ///     unique or primary-key violation.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="constraintCodes" /> is <see langword="null" />.</exception>
    public SqliteConstraintRefusalClassifier(IReadOnlyDictionary<string, string> constraintCodes)
    {
        ArgumentNullException.ThrowIfNull(constraintCodes);
        _constraintCodes = new Dictionary<string, string>(constraintCodes, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Creates a classifier from <see cref="Options" />.
    /// </summary>
    /// <param name="options">Constraint fragments and refusal codes to recognize.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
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

    private static bool IsUniqueOrPrimaryKeyViolation(SqliteException exception)
    {
        return exception.SqliteExtendedErrorCode is SqliteConstraintUnique or SqliteConstraintPrimaryKey ||
               (exception.SqliteErrorCode == SqliteConstraint &&
                (exception.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase) ||
                 exception.Message.Contains("PRIMARY KEY constraint failed", StringComparison.OrdinalIgnoreCase)));
    }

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
