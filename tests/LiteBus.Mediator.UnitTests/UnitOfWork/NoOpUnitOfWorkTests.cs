using System.Runtime.CompilerServices;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Queries;
using LiteBus.Queries.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Mediator.UnitTests.UnitOfWork;

/// <summary>
///     Verifies that the built-in no-op unit of work resolves and participates in a successful query pipeline.
/// </summary>
public sealed class NoOpUnitOfWorkTests
{
    [Fact]
    public async Task UseNoOpUnitOfWork_resolves_the_no_op_and_runs_a_query_through_it()
    {
        var services = new ServiceCollection();
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddQueries(queries => queries
                .Register<NoOpQuery>()
                .Register<NoOpQueryHandler>()
                .UseNoOpUnitOfWork());
        });
        var provider = services.BuildServiceProvider();
        await using var disposeProvider = provider.ConfigureAwait(false);

        using (var scope = provider.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<IUnitOfWork>().Should().BeOfType<NoOpUnitOfWork>();
            scope.ServiceProvider.GetRequiredService<NoOpUnitOfWork>().Should().BeSameAs(
                scope.ServiceProvider.GetRequiredService<IUnitOfWork>());
        }

        var unitOfWorkType = await provider.GetRequiredService<IQueryMediator>()
            .QueryAsync(new NoOpQuery())
            .ConfigureAwait(false);

        unitOfWorkType.Should().Be<NoOpUnitOfWork>();
    }

    private sealed class NoOpQuery : IQuery<Type>;

    private sealed class NoOpQueryHandler : IQueryHandler<NoOpQuery, Type>
    {
        private readonly IUnitOfWork _unitOfWork;

        public NoOpQueryHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public Task<Type> HandleAsync(NoOpQuery message, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_unitOfWork.GetType());
        }
    }
}
