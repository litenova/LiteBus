using System;
using System.Collections.Generic;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Extensions.Microsoft.Hosting;

namespace LiteBus.Extensions.UnitTests.Hosting;

/// <summary>
///     Covers host validation recording a failure instead of throwing when a check itself throws.
/// </summary>
public sealed class LiteBusHostValidationExtensionsTests
{
    /// <summary>
    ///     Confirms a provider that throws while resolving the composition model records one failure per model-backed check.
    /// </summary>
    [Fact]
    public void ValidateWithResult_CompositionModelResolutionThrows_ShouldRecordFailureForEachModelCheck()
    {
        IServiceProvider services = new ThrowingServiceProvider();
        var options = new LiteBusHostValidationOptions { ValidateRegistrations = false };

        var result = services.ValidateLiteBusHostWithResult(options);

        result.Failures.Should().HaveCount(2);
        result.Failures.Should().ContainSingle(failure =>
            failure.StartsWith("message contract round trip:", StringComparison.Ordinal)
            && failure.Contains("System.InvalidOperationException", StringComparison.Ordinal)
            && failure.Contains("composition model resolution failed", StringComparison.Ordinal));
        result.Failures.Should().ContainSingle(failure =>
            failure.StartsWith("event consistency:", StringComparison.Ordinal)
            && failure.Contains("composition model resolution failed", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Confirms the throwing overload surfaces collected check failures as a validation exception, not the raw check exception.
    /// </summary>
    [Fact]
    public void Validate_CompositionModelResolutionThrows_ShouldThrowValidationExceptionWithCollectedFailures()
    {
        IServiceProvider services = new ThrowingServiceProvider();
        var options = new LiteBusHostValidationOptions { ValidateRegistrations = false };

        var act = () => services.ValidateLiteBusHost(options);

        var exception = act.Should().Throw<LiteBusHostValidationException>().Which;
        exception.Failures.Should().HaveCount(2);
        exception.Failures.Should().ContainSingle(failure =>
            failure.StartsWith("message contract round trip:", StringComparison.Ordinal));
        exception.Failures.Should().ContainSingle(failure =>
            failure.StartsWith("event consistency:", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Confirms every check runs when the provider throws for every service type.
    /// </summary>
    [Fact]
    public void ValidateWithResult_ProviderThrowsForEveryService_ShouldCollectFailuresFromEveryCheck()
    {
        IServiceProvider services = new ThrowingServiceProvider();

        var result = services.ValidateLiteBusHostWithResult();

        result.Failures.Should().HaveCount(4);
        result.Failures.Should().ContainSingle(failure =>
            failure.StartsWith("host manifest:", StringComparison.Ordinal));
        result.Failures.Should().ContainSingle(failure =>
            failure.StartsWith("hosted services:", StringComparison.Ordinal));
        result.Failures.Should().ContainSingle(failure =>
            failure.StartsWith("message contract round trip:", StringComparison.Ordinal));
        result.Failures.Should().ContainSingle(failure =>
            failure.StartsWith("event consistency:", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Confirms a composition model that throws while its sections are read records an event consistency failure.
    /// </summary>
    [Fact]
    public void ValidateWithResult_CompositionModelSectionsThrow_ShouldRecordEventConsistencyFailure()
    {
        IServiceProvider services = new StubServiceProvider(new ThrowingCompositionModel());
        var options = new LiteBusHostValidationOptions
        {
            ValidateRegistrations = false,
            ValidateContractRoundTrips = false,
        };

        var result = services.ValidateLiteBusHostWithResult(options);

        result.Failures.Should().ContainSingle(failure =>
            failure.StartsWith("event consistency:", StringComparison.Ordinal)
            && failure.Contains("sections boom", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Confirms a null provider still throws instead of being recorded as a failure.
    /// </summary>
    [Fact]
    public void ValidateWithResult_NullServices_ShouldThrowArgumentNullException()
    {
        IServiceProvider services = null!;

        var act = () => LiteBusHostValidationExtensions.ValidateLiteBusHostWithResult(services);

        act.Should().Throw<ArgumentNullException>();
    }

    private sealed class ThrowingServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            throw new InvalidOperationException("composition model resolution failed");
        }
    }

    private sealed class StubServiceProvider : IServiceProvider
    {
        private readonly ICompositionModel _model;

        public StubServiceProvider(ICompositionModel model)
        {
            _model = model;
        }

        public object? GetService(Type serviceType)
        {
            return serviceType == typeof(ICompositionModel) ? _model : null;
        }
    }

    private sealed class ThrowingCompositionModel : ICompositionModel
    {
        public IMessageCatalog Messages => throw new InvalidOperationException("messages boom");

        public IReadOnlyList<MessageDeclarationRecord> DeclarationsFor(Type messageType)
        {
            throw new InvalidOperationException("declarations boom");
        }

        public IReadOnlyCollection<string> DeclaredPolicyNames => throw new InvalidOperationException("declared boom");

        public IReadOnlyCollection<string> RegisteredPolicyNames => throw new InvalidOperationException("registered boom");

        public IReadOnlyList<ContractRegistration> Contracts => throw new InvalidOperationException("contracts boom");

        public IReadOnlyList<CompositionPortEntry> Ports => throw new InvalidOperationException("ports boom");

        public IReadOnlyList<ICompositionSectionSource> Sections => throw new InvalidOperationException("sections boom");

        public string ToJson()
        {
            throw new InvalidOperationException("json boom");
        }
    }
}
