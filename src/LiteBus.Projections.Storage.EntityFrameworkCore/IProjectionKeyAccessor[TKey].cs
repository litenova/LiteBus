namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Maps one read-model key to the ordered primary-key component values Entity Framework Core expects.
/// </summary>
/// <typeparam name="TKey">The read-model primary key type.</typeparam>
/// <remarks>
///     The runner uses the default name-based extraction when no accessor is registered for <typeparamref name="TKey" />:
///     each primary-key property is read from the key member with the same name. Register an implementation in
///     <see cref="ProjectionKeyAccessorRegistry" /> when the key shape cannot be matched by name, for example a
///     packed string or an encrypted composite.
/// </remarks>
public interface IProjectionKeyAccessor<TKey>
    where TKey : notnull
{
    /// <summary>
    ///     Converts one read-model key to its ordered primary-key component values.
    /// </summary>
    /// <param name="key">The read-model key to decompose.</param>
    /// <returns>The component values in primary-key property order.</returns>
    object?[] ToKeyValues(TKey key);
}
