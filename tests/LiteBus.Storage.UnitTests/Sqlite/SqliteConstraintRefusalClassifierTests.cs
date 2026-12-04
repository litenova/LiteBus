using System;
using System.Collections.Generic;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.UnitTests.Sqlite;

/// <summary>
///     Verifies that the SQLite constraint classifier maps unique and primary-key violations to denials.
/// </summary>
public sealed class SqliteConstraintRefusalClassifierTests
{
    /// <summary>
    ///     Verifies that a unique violation matching a configured fragment becomes a denial.
    /// </summary>
    [Fact]
    public void Unique_violation_with_a_mapped_fragment_is_denied()
    {
        var classifier = NewClassifier(("orders.reference", "ORDER_REFERENCE_TAKEN"));

        var recognized = classifier.TryClassify(
            Violation("UNIQUE constraint failed: orders.reference", 2067),
            out var refusal);

        recognized.Should().BeTrue();
        refusal.Outcome.Should().Be(MediationOutcome.Denied);
        refusal.Code.Should().Be("ORDER_REFERENCE_TAKEN");
        refusal.Reason.Should().Contain("orders.reference");
    }

    /// <summary>
    ///     Verifies that a primary-key violation matching a configured fragment becomes a denial.
    /// </summary>
    [Fact]
    public void Primary_key_violation_with_a_mapped_fragment_is_denied()
    {
        var classifier = NewClassifier(("orders.id", "ORDER_ID_TAKEN"));

        var recognized = classifier.TryClassify(
            Violation("PRIMARY KEY constraint failed: orders.id", 1555),
            out var refusal);

        recognized.Should().BeTrue();
        refusal.Outcome.Should().Be(MediationOutcome.Denied);
        refusal.Code.Should().Be("ORDER_ID_TAKEN");
    }

    /// <summary>
    ///     Verifies that the primary constraint code falls back to the message text when no extended code is set.
    /// </summary>
    [Fact]
    public void Primary_constraint_code_is_matched_from_the_message()
    {
        var classifier = NewClassifier(("orders.reference", "ORDER_REFERENCE_TAKEN"));

        var recognized = classifier.TryClassify(
            Violation("UNIQUE constraint failed: orders.reference", 19),
            out var refusal);

        recognized.Should().BeTrue();
        refusal.Code.Should().Be("ORDER_REFERENCE_TAKEN");
    }

    /// <summary>
    ///     Verifies that a foreign-key violation is not rewritten as a user refusal.
    /// </summary>
    [Fact]
    public void Foreign_key_violation_is_not_classified_as_a_refusal()
    {
        var classifier = NewClassifier(("orders.owner_id", "OWNER_MISSING"));

        var recognized = classifier.TryClassify(
            Violation("FOREIGN KEY constraint failed: orders.owner_id", 787),
            out _);

        recognized.Should().BeFalse();
    }

    /// <summary>
    ///     Verifies that a matching violation is found in a nested inner exception.
    /// </summary>
    [Fact]
    public void Wrapped_violation_is_found_in_the_inner_exception_chain()
    {
        var classifier = NewClassifier(("orders.reference", "ORDER_REFERENCE_TAKEN"));
        var wrapped = new InvalidOperationException(
            "the commit failed",
            new InvalidOperationException("the session failed", Violation("UNIQUE constraint failed: orders.reference", 2067)));

        var recognized = classifier.TryClassify(wrapped, out var refusal);

        recognized.Should().BeTrue();
        refusal.Code.Should().Be("ORDER_REFERENCE_TAKEN");
    }

    /// <summary>
    ///     Verifies that a matching violation in any member of an aggregate is found.
    /// </summary>
    [Fact]
    public void Violation_after_an_unrelated_aggregate_failure_is_found()
    {
        var classifier = NewClassifier(("orders.reference", "ORDER_REFERENCE_TAKEN"));
        var aggregate = new AggregateException(
            new InvalidOperationException("an unrelated failure in the same batch"),
            new InvalidOperationException("the session failed", Violation("UNIQUE constraint failed: orders.reference", 2067)));

        var recognized = classifier.TryClassify(aggregate, out var refusal);

        recognized.Should().BeTrue();
        refusal.Code.Should().Be("ORDER_REFERENCE_TAKEN");
    }

    /// <summary>
    ///     Verifies that fragment matching ignores case on both sides.
    /// </summary>
    [Fact]
    public void Constraint_fragments_match_case_insensitively()
    {
        var classifier = NewClassifier(("ORDERS.REFERENCE", "ORDER_REFERENCE_TAKEN"));

        var recognized = classifier.TryClassify(
            Violation("UNIQUE constraint failed: orders.reference", 2067),
            out var refusal);

        recognized.Should().BeTrue();
        refusal.Code.Should().Be("ORDER_REFERENCE_TAKEN");
    }

    /// <summary>
    ///     Verifies that an unmapped constraint and unrelated faults pass through unchanged.
    /// </summary>
    [Fact]
    public void Unmapped_or_unrelated_faults_pass_through()
    {
        var classifier = NewClassifier(("orders.reference", "ORDER_REFERENCE_TAKEN"));

        classifier.TryClassify(Violation("UNIQUE constraint failed: orders.other", 2067), out _)
            .Should().BeFalse();
        classifier.TryClassify(new InvalidOperationException("boom"), out _).Should().BeFalse();
        classifier.TryClassify(new OperationCanceledException(), out _).Should().BeFalse();
    }

    /// <summary>
    ///     Verifies that the options constructor recognizes the same constraint map.
    /// </summary>
    [Fact]
    public void Options_construction_recognizes_the_same_map()
    {
        var classifier = new SqliteConstraintRefusalClassifier(
            new SqliteConstraintRefusalClassifier.Options(
                new Dictionary<string, string> { ["orders.reference"] = "ORDER_REFERENCE_TAKEN" }));

        var recognized = classifier.TryClassify(
            Violation("UNIQUE constraint failed: orders.reference", 2067),
            out var refusal);

        recognized.Should().BeTrue();
        refusal.Outcome.Should().Be(MediationOutcome.Denied);
        refusal.Code.Should().Be("ORDER_REFERENCE_TAKEN");
    }

    /// <summary>
    ///     Verifies that null inputs are rejected.
    /// </summary>
    [Fact]
    public void Null_inputs_are_rejected()
    {
        var classifier = NewClassifier(("orders.reference", "ORDER_REFERENCE_TAKEN"));

        var classify = () => classifier.TryClassify(null!, out _);
        classify.Should().Throw<ArgumentNullException>();

        IReadOnlyDictionary<string, string> missingMap = null!;
        var dictionary = () => new SqliteConstraintRefusalClassifier(missingMap);
        dictionary.Should().Throw<ArgumentNullException>();

        SqliteConstraintRefusalClassifier.Options missingOptions = null!;
        var options = () => new SqliteConstraintRefusalClassifier(missingOptions);
        options.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Builds a classifier from one or more constraint-to-code pairs.
    /// </summary>
    /// <param name="mappings">The constraint fragments and refusal codes to recognize.</param>
    /// <returns>The configured classifier.</returns>
    private static SqliteConstraintRefusalClassifier NewClassifier(
        params (string Fragment, string Code)[] mappings)
    {
        var codes = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var mapping in mappings)
        {
            codes[mapping.Fragment] = mapping.Code;
        }

        return new SqliteConstraintRefusalClassifier(codes);
    }

    /// <summary>
    ///     Creates a SQLite exception carrying the supplied message and error codes.
    /// </summary>
    /// <param name="message">The SQLite error message.</param>
    /// <param name="extendedErrorCode">The extended SQLite error code.</param>
    /// <returns>The SQLite exception.</returns>
    private static SqliteException Violation(string message, int extendedErrorCode)
    {
        return new SqliteException(message, 19, extendedErrorCode);
    }
}
