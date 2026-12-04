using System.Collections;
using System.Linq.Expressions;
using Marten.Linq;
using Marten.Linq.Includes;

namespace LiteBus.Storage.UnitTests.Projections.Marten;

/// <summary>
///     In-memory queryable that stands in for the Marten LINQ provider in the projection runner tests.
/// </summary>
/// <typeparam name="T">The document type.</typeparam>
internal sealed class FakeMartenQueryable<T> : IMartenQueryable<T>
{
    private readonly IQueryable<T> inner;

    public FakeMartenQueryable(IQueryable<T> inner)
    {
        ArgumentNullException.ThrowIfNull(inner);

        this.inner = inner;
    }

    public Type ElementType => this.inner.ElementType;

    public Expression Expression => this.inner.Expression;

    public IQueryProvider Provider => this.inner.Provider;

    public IEnumerator<T> GetEnumerator()
    {
        return this.inner.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.inner.GetEnumerator();
    }

    public IMartenQueryable<T> Include<TInclude>(Expression<Func<T, object>> idSource, Action<TInclude> callback)
        where TInclude : notnull
    {
        throw new NotSupportedException("Fake Marten queryable does not support includes.");
    }

    public IMartenQueryable<T> Include<TInclude>(
        Expression<Func<T, object>> idSource,
        Action<TInclude> callback,
        Expression<Func<TInclude, bool>> filter)
        where TInclude : notnull
    {
        throw new NotSupportedException("Fake Marten queryable does not support includes.");
    }

    public IMartenQueryable<T> Include<TInclude>(Expression<Func<T, object>> idSource, IList<TInclude> list)
        where TInclude : notnull
    {
        throw new NotSupportedException("Fake Marten queryable does not support includes.");
    }

    public IMartenQueryable<T> Include<TInclude>(
        Expression<Func<T, object>> idSource,
        IList<TInclude> list,
        Expression<Func<TInclude, bool>> filter)
        where TInclude : notnull
    {
        throw new NotSupportedException("Fake Marten queryable does not support includes.");
    }

    public IMartenQueryable<T> Include<TInclude, TKey>(
        Expression<Func<T, object>> idSource,
        IDictionary<TKey, TInclude> dictionary)
        where TInclude : notnull
        where TKey : notnull
    {
        throw new NotSupportedException("Fake Marten queryable does not support includes.");
    }

    public IMartenQueryable<T> Include<TInclude, TKey>(
        Expression<Func<T, object>> idSource,
        IDictionary<TKey, TInclude> dictionary,
        Expression<Func<TInclude, bool>> filter)
        where TInclude : notnull
        where TKey : notnull
    {
        throw new NotSupportedException("Fake Marten queryable does not support includes.");
    }

    public IMartenQueryableIncludeBuilder<T, TInclude> Include<TInclude>(Action<TInclude> callback)
        where TInclude : notnull
    {
        throw new NotSupportedException("Fake Marten queryable does not support includes.");
    }

    public IMartenQueryableIncludeBuilder<T, TInclude> Include<TInclude>(IList<TInclude> list)
        where TInclude : notnull
    {
        throw new NotSupportedException("Fake Marten queryable does not support includes.");
    }

    public IMartenQueryableIncludeBuilder<T, TKey, TInclude> Include<TKey, TInclude>(
        IDictionary<TKey, TInclude> dictionary)
        where TInclude : notnull
        where TKey : notnull
    {
        throw new NotSupportedException("Fake Marten queryable does not support includes.");
    }

    public IMartenQueryableIncludeBuilder<T, TKey, TInclude> Include<TKey, TInclude>(
        IDictionary<TKey, IList<TInclude>> dictionary)
        where TInclude : notnull
        where TKey : notnull
    {
        throw new NotSupportedException("Fake Marten queryable does not support includes.");
    }

    public IMartenQueryableIncludeBuilder<T, TKey, TInclude> Include<TKey, TInclude>(
        IDictionary<TKey, List<TInclude>> dictionary)
        where TInclude : notnull
        where TKey : notnull
    {
        throw new NotSupportedException("Fake Marten queryable does not support includes.");
    }

    public IMartenQueryable<T> WhereSub<TSub>(Expression<Func<TSub, bool>> predicate)
        where TSub : T
    {
        throw new NotSupportedException("Fake Marten queryable does not support subclass filters.");
    }
}
