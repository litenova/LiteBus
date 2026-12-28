using System;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Saga.Storage.EntityFrameworkCore;

/// <summary>
///     Selects Entity Framework Core storage on a <see cref="SagaModuleBuilder" />.
/// </summary>
public static class SagaModuleBuilderEfCoreExtensions
{
    /// <summary>
    ///     Selects Entity Framework Core durable saga storage for the current saga composition.
    /// </summary>
    /// <typeparam name="TContext">The application database context type implementing <see cref="ISagaDbContext" />.</typeparam>
    /// <param name="builder">The saga module builder.</param>
    /// <param name="configure">An optional callback to configure saga store options.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">The options produced by <paramref name="configure" /> fail validation.</exception>
    public static SagaModuleBuilder UseEntityFrameworkCoreStorage<TContext>(
        this SagaModuleBuilder builder,
        Action<EntityFrameworkCoreSagaStoreOptions>? configure = null)
        where TContext : DbContext, ISagaDbContext
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new EntityFrameworkCoreSagaStoreOptions();
        configure?.Invoke(options);
        options.Validate();

        return builder.RegisterStorage(new EfCoreSagaModule<TContext>(options));
    }
}
