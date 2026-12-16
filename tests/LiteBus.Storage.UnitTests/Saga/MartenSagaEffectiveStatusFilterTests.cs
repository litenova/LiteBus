using System.Reflection;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Storage.Marten;

namespace LiteBus.Storage.UnitTests.Saga;

/// <summary>
///     Verifies the Marten saga query and purge predicates classify documents by effective status, so a
///     pre-version-2 document that carries only the legacy completion flag behaves as completed.
/// </summary>
/// <remarks>
///     The filter methods on <see cref="MartenSagaStore" /> are private, so the test invokes them by name over a
///     typed in-memory queryable of <see cref="MartenSagaDocument" /> values. The assertions run the production
///     predicate code; only the Marten SQL translation stays covered by the integration tests.
/// </remarks>
public sealed class MartenSagaEffectiveStatusFilterTests
{
    /// <summary>
    ///     Verifies the completed query predicate includes legacy completed documents and the negated predicate
    ///     excludes them.
    /// </summary>
    [Fact]
    public void Query_WhenIsCompletedIsSet_ShouldUseEffectiveStatus()
    {
        var queryable = CreateQueryable();

        var completed = ApplyQueryFilter(queryable, isCompleted: true, status: null);
        var notCompleted = ApplyQueryFilter(queryable, isCompleted: false, status: null);

        completed.Should().BeEquivalentTo(["legacy-completed", "plain-completed"]);
        notCompleted.Should().BeEquivalentTo(["plain-running", "waiting"]);
    }

    /// <summary>
    ///     Verifies the status query predicate compares effective status, so completed matches the legacy flag and
    ///     running excludes it.
    /// </summary>
    [Fact]
    public void Query_WhenStatusIsSet_ShouldUseEffectiveStatus()
    {
        var queryable = CreateQueryable();

        var completed = ApplyQueryFilter(queryable, isCompleted: null, status: SagaStatus.Completed);
        var running = ApplyQueryFilter(queryable, isCompleted: null, status: SagaStatus.Running);
        var waiting = ApplyQueryFilter(queryable, isCompleted: null, status: SagaStatus.Waiting);

        completed.Should().BeEquivalentTo(["legacy-completed", "plain-completed"]);
        running.Should().ContainSingle().Which.Should().Be("plain-running");
        waiting.Should().ContainSingle().Which.Should().Be("waiting");
    }

    /// <summary>
    ///     Verifies purge predicates treat legacy completed documents as completed, including the completed-before
    ///     cutoff.
    /// </summary>
    [Fact]
    public void Purge_WhenCompletedPredicatesAreSet_ShouldUseEffectiveStatus()
    {
        var queryable = CreateQueryable();

        var completed = ApplyPurgeFilter(queryable, isCompleted: true, completedBefore: null);
        var notCompleted = ApplyPurgeFilter(queryable, isCompleted: false, completedBefore: null);
        var beforeLegacy = ApplyPurgeFilter(
            queryable,
            isCompleted: null,
            completedBefore: new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var beforePlain = ApplyPurgeFilter(
            queryable,
            isCompleted: null,
            completedBefore: new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero));

        completed.Should().BeEquivalentTo(["legacy-completed", "plain-completed"]);
        notCompleted.Should().BeEquivalentTo(["plain-running", "waiting"]);
        beforeLegacy.Should().ContainSingle().Which.Should().Be("legacy-completed");
        beforePlain.Should().BeEquivalentTo(["legacy-completed", "plain-completed"]);
    }

    /// <summary>
    ///     Builds an in-memory queryable over one document per effective-status combination.
    /// </summary>
    /// <returns>The queryable handed to the production filter methods.</returns>
    private static IQueryable<MartenSagaDocument> CreateQueryable()
    {
        var documents = new List<MartenSagaDocument>
        {
            Document("legacy-completed", SagaStatus.Running, true, 1),
            Document("plain-completed", SagaStatus.Completed, null, 2),
            Document("plain-running", SagaStatus.Running, null, 3),
            Document("waiting", SagaStatus.Waiting, false, 4),
        };
        return documents.AsQueryable();
    }

    /// <summary>
    ///     Builds one saga document with the given effective-status inputs.
    /// </summary>
    /// <param name="id">The document identifier, also used as the correlation identifier.</param>
    /// <param name="status">The stored lifecycle state.</param>
    /// <param name="legacyIsCompleted">The pre-version-2 completion flag, or <see langword="null" /> when absent.</param>
    /// <param name="day">The January 2026 day used for the create and update stamps.</param>
    /// <returns>The document handed to the production filter methods.</returns>
    private static MartenSagaDocument Document(string id, SagaStatus status, bool? legacyIsCompleted, int day)
    {
        return new MartenSagaDocument
        {
            Id = id,
            CorrelationId = id,
            SagaDefinitionId = "orders",
            TenantId = string.Empty,
            StateJson = "{}",
            Version = 1,
            Status = status,
            LegacyIsCompleted = legacyIsCompleted,
            CreatedAt = Day(day),
            UpdatedAt = Day(day),
        };
    }

    /// <summary>
    ///     Applies the production query filter and reads the matching document identifiers.
    /// </summary>
    /// <param name="queryable">The in-memory document queryable.</param>
    /// <param name="isCompleted">The completed predicate under test.</param>
    /// <param name="status">The status predicate under test.</param>
    /// <returns>The identifiers of the matching documents.</returns>
    private static List<string> ApplyQueryFilter(IQueryable<MartenSagaDocument> queryable, bool? isCompleted, SagaStatus? status)
    {
        var filter = new SagaQueryFilter { IsCompleted = isCompleted, Status = status };
        return InvokeFilter("ApplyQueryFilters", queryable, filter);
    }

    /// <summary>
    ///     Applies the production purge filter and reads the matching document identifiers.
    /// </summary>
    /// <param name="queryable">The in-memory document queryable.</param>
    /// <param name="isCompleted">The completed predicate under test.</param>
    /// <param name="completedBefore">The completed-before cutoff under test.</param>
    /// <returns>The identifiers of the matching documents.</returns>
    private static List<string> ApplyPurgeFilter(IQueryable<MartenSagaDocument> queryable, bool? isCompleted, DateTimeOffset? completedBefore)
    {
        var filter = new SagaPurgeFilter { IsCompleted = isCompleted, CompletedBefore = completedBefore };
        return InvokeFilter("ApplyPurgeFilters", queryable, filter);
    }

    /// <summary>
    ///     Invokes one private filter method on <see cref="MartenSagaStore" /> and projects the result to document
    ///     identifiers.
    /// </summary>
    /// <param name="methodName">The private filter method name.</param>
    /// <param name="queryable">The in-memory document queryable.</param>
    /// <param name="filter">The filter instance handed to the method.</param>
    /// <returns>The identifiers of the matching documents.</returns>
    private static List<string> InvokeFilter(string methodName, IQueryable<MartenSagaDocument> queryable, object filter)
    {
        var method = typeof(MartenSagaStore).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static)!;
        var result = (IEnumerable<MartenSagaDocument>) method.Invoke(null, [queryable, filter])!;
        return result.Select(document => document.Id).ToList();
    }

    /// <summary>
    ///     Returns one January 2026 timestamp used as a document stamp.
    /// </summary>
    /// <param name="day">The day of the month.</param>
    /// <returns>The timestamp at the start of the day in UTC.</returns>
    private static DateTimeOffset Day(int day)
    {
        return new DateTimeOffset(2026, 1, day, 0, 0, 0, TimeSpan.Zero);
    }
}
