using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Commands;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Storage.UnitTests.Sqlite.Commands;

/// <summary>
///     Verifies that repeating the same registration on one command module builder is a no-op, while a conflicting
///     unit of work still fails composition.
/// </summary>
public sealed class CommandModuleBuilderDuplicateRegistrationTests
{
    /// <summary>
    ///     Verifies that registering the same unit of work type twice leaves the builder unchanged instead of throwing.
    /// </summary>
    [Fact]
    public void UseUnitOfWork_with_the_same_type_twice_is_a_no_op()
    {
        var builder = new CommandModuleBuilder();

        var act = () =>
        {
            builder.UseUnitOfWork<FirstUnitOfWork>();
            builder.UseUnitOfWork<FirstUnitOfWork>();
        };

        act.Should().NotThrow();
    }

    /// <summary>
    ///     Verifies that registering a different unit of work type afterwards still fails composition.
    /// </summary>
    [Fact]
    public void UseUnitOfWork_with_a_different_type_afterwards_throws()
    {
        var builder = new CommandModuleBuilder();
        builder.UseUnitOfWork<FirstUnitOfWork>();

        var act = () => builder.UseUnitOfWork<SecondUnitOfWork>();

        act.Should().Throw<LiteBusConfigurationException>();
    }

    /// <summary>
    ///     Verifies that enabling idempotency twice leaves the builder unchanged instead of registering twice.
    /// </summary>
    [Fact]
    public void EnableIdempotency_twice_is_a_no_op()
    {
        var builder = new CommandModuleBuilder();

        var act = () =>
        {
            builder.EnableIdempotency();
            builder.EnableIdempotency();
        };

        act.Should().NotThrow();
    }

    /// <summary>
    ///     A unit of work that commits nothing, standing in for an application registration.
    /// </summary>
    private sealed class FirstUnitOfWork : IUnitOfWork
    {
        /// <inheritdoc />
        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     A second unit of work type that conflicts with <see cref="FirstUnitOfWork" /> on one builder.
    /// </summary>
    private sealed class SecondUnitOfWork : IUnitOfWork
    {
        /// <inheritdoc />
        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }
}
