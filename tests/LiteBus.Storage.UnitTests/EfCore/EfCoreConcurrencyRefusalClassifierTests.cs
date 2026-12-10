using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests.EfCore;

public sealed class EfCoreConcurrencyRefusalClassifierTests
{
    private readonly EfCoreConcurrencyRefusalClassifier _classifier = new();

    [Fact]
    public void TryClassify_ConcurrencyException_ReturnsConflict()
    {
        var handled = _classifier.TryClassify(new DbUpdateConcurrencyException(), out var refusal);

        handled.Should().BeTrue();
        refusal.Code.Should().Be(ConcurrencyRefusalCodes.Conflict);
    }

    [Fact]
    public void TryClassify_UnrelatedException_ReturnsFalse()
    {
        var handled = _classifier.TryClassify(new InvalidOperationException("No store."), out var refusal);

        handled.Should().BeFalse();
        refusal.Should().Be(default(Refusal));
    }

    [Fact]
    public void TryClassify_WrappedConcurrencyException_ReturnsConflict()
    {
        var wrapped = new InvalidOperationException(
            "Save failed.",
            new DbUpdateConcurrencyException());

        var handled = _classifier.TryClassify(wrapped, out var refusal);

        handled.Should().BeTrue();
        refusal.Code.Should().Be(ConcurrencyRefusalCodes.Conflict);
    }

    [Fact]
    public void TryClassify_AggregatedConcurrencyException_ReturnsConflict()
    {
        var aggregated = new AggregateException(
            new InvalidOperationException("First."),
            new DbUpdateConcurrencyException());

        var handled = _classifier.TryClassify(aggregated, out var refusal);

        handled.Should().BeTrue();
        refusal.Code.Should().Be(ConcurrencyRefusalCodes.Conflict);
    }

    [Fact]
    public void TryClassify_Null_Throws()
    {
        var act = () => _classifier.TryClassify(null!, out _);

        act.Should().Throw<ArgumentNullException>();
    }
}
