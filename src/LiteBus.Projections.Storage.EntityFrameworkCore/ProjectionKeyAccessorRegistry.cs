using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Holds the composite-key accessors the Entity Framework Core projection runner applies per key type.
/// </summary>
/// <remarks>
///     An identical repeat registration, including a repeat of the same accessor type, is a no-op. A conflicting
///     repeat fails and names both the registered and the rejected accessor, following the shared registry
///     conflict rule. A deliberate override calls
///     <see cref="Replace{TKey}(IProjectionKeyAccessor{TKey})" />. Registrations and lookups synchronize on one
///     lock, so concurrent composition and projection attempts cannot observe a partially updated registry.
/// </remarks>
public sealed class ProjectionKeyAccessorRegistry
{
    /// <summary>
    ///     The accessors keyed by read-model key type.
    /// </summary>
    private readonly Dictionary<Type, object> _accessors = new();

    /// <summary>
    ///     Guards the accessor dictionary so registration, replacement, and lookup stay atomic.
    /// </summary>
    private readonly object _sync = new();

    /// <summary>
    ///     Initializes a new instance of the <see cref="ProjectionKeyAccessorRegistry" /> class.
    /// </summary>
    public ProjectionKeyAccessorRegistry()
    {
    }

    /// <summary>
    ///     Registers the accessor used to decompose <typeparamref name="TKey" /> into primary-key components.
    /// </summary>
    /// <typeparam name="TKey">The read-model primary key type.</typeparam>
    /// <param name="accessor">The accessor that decomposes the key.</param>
    /// <returns>The current registry so registrations chain.</returns>
    public ProjectionKeyAccessorRegistry Register<TKey>(IProjectionKeyAccessor<TKey> accessor)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(accessor);

        lock (_sync)
        {
            if (_accessors.TryGetValue(typeof(TKey), out var existing))
            {
                if (ReferenceEquals(existing, accessor) || existing.GetType() == accessor.GetType())
                {
                    return this;
                }

                throw new InvalidOperationException(
                    $"A key accessor for '{typeof(TKey).FullName}' is already registered as " +
                    $"'{existing.GetType().FullName}'. Registering '{accessor.GetType().FullName}' conflicts with it. " +
                    "Call Replace to override the existing registration deliberately.");
            }

            _accessors[typeof(TKey)] = accessor;
            return this;
        }
    }

    /// <summary>
    ///     Deliberately overrides the accessor used to decompose <typeparamref name="TKey" />.
    /// </summary>
    /// <typeparam name="TKey">The read-model primary key type.</typeparam>
    /// <param name="accessor">The accessor that replaces the current registration.</param>
    /// <returns>The current registry so registrations chain.</returns>
    public ProjectionKeyAccessorRegistry Replace<TKey>(IProjectionKeyAccessor<TKey> accessor)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(accessor);

        lock (_sync)
        {
            _accessors[typeof(TKey)] = accessor;
        }

        return this;
    }

    /// <summary>
    ///     Converts one read-model key to its ordered primary-key component values.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The read-model primary key type.</typeparam>
    /// <param name="dbContext">The database context carrying the read-model mapping.</param>
    /// <param name="key">The read-model key to decompose.</param>
    /// <returns>The component values in primary-key property order.</returns>
    internal object?[] ToKeyValues<TReadModel, TKey>(DbContext dbContext, TKey key)
        where TReadModel : class
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(key);

        IProjectionKeyAccessor<TKey>? accessor;

        lock (_sync)
        {
            accessor = _accessors.TryGetValue(typeof(TKey), out var boxed)
                ? (IProjectionKeyAccessor<TKey>) boxed
                : null;
        }

        if (accessor is not null)
        {
            return accessor.ToKeyValues(key)
                ?? throw new InvalidOperationException(
                    $"The key accessor '{accessor.GetType().FullName}' returned a null component list for key type " +
                    $"'{typeof(TKey).FullName}'. Return the component values in primary-key property order.");
        }

        return ExtractKeyValues<TReadModel, TKey>(dbContext, key);
    }

    /// <summary>
    ///     Reads the ordered primary-key property names of one mapped read model.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <param name="dbContext">The database context carrying the read-model mapping.</param>
    /// <returns>The primary-key property names in key order.</returns>
    internal static IReadOnlyList<string> KeyPropertyNames<TReadModel>(DbContext dbContext)
        where TReadModel : class
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        return FindPrimaryKey<TReadModel>(dbContext).Properties.Select(property => property.Name).ToArray();
    }

    /// <summary>
    ///     Decomposes one key without a registered accessor by matching key members to key properties by name.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The read-model primary key type.</typeparam>
    /// <param name="dbContext">The database context carrying the read-model mapping.</param>
    /// <param name="key">The read-model key to decompose.</param>
    /// <returns>The component values in primary-key property order.</returns>
    private static object?[] ExtractKeyValues<TReadModel, TKey>(DbContext dbContext, TKey key)
        where TReadModel : class
        where TKey : notnull
    {
        var primaryKey = FindPrimaryKey<TReadModel>(dbContext);

        if (primaryKey.Properties.Count == 1)
        {
            return [key];
        }

        if (key is object?[] supplied)
        {
            if (supplied.Length != primaryKey.Properties.Count)
            {
                throw new InvalidOperationException(
                    $"Read model '{typeof(TReadModel).FullName}' has a composite primary key with " +
                    $"{primaryKey.Properties.Count} components, but the supplied key carries {supplied.Length} " +
                    "values. Supply one value per key component in key order.");
            }

            return [.. supplied];
        }

        var keyType = typeof(TKey);
        var values = new object?[primaryKey.Properties.Count];

        for (var index = 0; index < primaryKey.Properties.Count; index++)
        {
            var propertyName = primaryKey.Properties[index].Name;
            MemberInfo? member = keyType.GetProperty(
                    propertyName,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase)
                ?? (MemberInfo?) keyType.GetField(
                    propertyName,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);

            if (member is null)
            {
                throw new InvalidOperationException(
                    $"Read model '{typeof(TReadModel).FullName}' has a composite primary key with component " +
                    $"'{propertyName}', but key type '{keyType.FullName}' has no public property or field with " +
                    $"that name. Register an '{nameof(IProjectionKeyAccessor<TKey>)}' for the key type.");
            }

            values[index] = member is PropertyInfo property ? property.GetValue(key) : ((FieldInfo) member).GetValue(key);
        }

        return values;
    }

    /// <summary>
    ///     Loads the primary key of one mapped read model, failing when it is missing.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <param name="dbContext">The database context carrying the read-model mapping.</param>
    /// <returns>The configured primary key.</returns>
    private static IKey FindPrimaryKey<TReadModel>(DbContext dbContext)
        where TReadModel : class
    {
        var entityType = dbContext.Model.FindEntityType(typeof(TReadModel));

        if (entityType is null)
        {
            throw new InvalidOperationException(
                $"Read model '{typeof(TReadModel).FullName}' is not mapped in database context " +
                $"'{dbContext.GetType().FullName}'. Map it with a primary key before projecting it.");
        }

        return entityType.FindPrimaryKey() ??
            throw new InvalidOperationException(
                $"Read model '{typeof(TReadModel).FullName}' has no primary key. Configure one before projecting it.");
    }
}
