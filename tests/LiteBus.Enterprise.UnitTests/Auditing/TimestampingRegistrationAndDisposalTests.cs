using System.Collections;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AwesomeAssertions;
using LiteBus.Auditing;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Anchors.Timestamping;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Enterprise.UnitTests.Auditing;

/// <summary>
///     Verifies that timestamping registration carries options and that the signer owns its client.
/// </summary>
public sealed class TimestampingRegistrationAndDisposalTests
{
    [Fact]
    public void Authority_overload_registers_options_for_the_given_authority()
    {
        var builder = new AuditingModuleBuilder();
        var authority = new Uri("https://tsa.example.test/timestamp");

        builder.UseHashChain(chain => chain.TimestampCheckpoints(authority));

        var configuration = BuildTimestampingModule(builder);
        configuration.DependencyRegistry.Should().ContainSingle();
        var descriptor = configuration.DependencyRegistry.Single();
        descriptor.DependencyType.Should().Be<Rfc3161TimestampOptions>();
        descriptor.Instance.Should().BeOfType<Rfc3161TimestampOptions>()
            .Which.Authority.Should().Be(authority);
    }

    [Fact]
    public void Options_overload_registers_the_pinned_authority_certificates()
    {
        using var certificate = CreateTimestampAuthorityCertificate();
        var options = new Rfc3161TimestampOptions(new Uri("https://tsa.example.test/timestamp"))
        {
            TrustedSignerCertificates = [certificate],
        };
        var builder = new AuditingModuleBuilder();

        builder.UseHashChain(chain => chain.TimestampCheckpoints(options));

        var configuration = BuildTimestampingModule(builder);
        var registered = configuration.DependencyRegistry.Single()
            .Instance.Should().BeOfType<Rfc3161TimestampOptions>().Subject;
        registered.TrustedSignerCertificates.Should().ContainSingle()
            .Which.RawData.Should().Equal(certificate.RawData);
    }

    [Fact]
    public void Registering_identical_timestamping_twice_registers_the_module_once()
    {
        var builder = new AuditingModuleBuilder();
        var authority = new Uri("https://tsa.example.test/timestamp");

        builder.UseHashChain(chain => chain.TimestampCheckpoints(authority));
        builder.UseHashChain(chain => chain.TimestampCheckpoints(authority));

        builder.CollectSubModules().OfType<Rfc3161TimestampingModule>()
            .Should().ContainSingle();
    }

    [Fact]
    public void Registering_the_same_authority_with_distinct_uri_instances_registers_the_module_once()
    {
        var builder = new AuditingModuleBuilder();

        builder.UseHashChain(chain => chain.TimestampCheckpoints(
            new Uri("https://tsa.example.com/rfc3161")));
        builder.UseHashChain(chain => chain.TimestampCheckpoints(
            new Uri("https://tsa.example.com/rfc3161")));

        builder.CollectSubModules().OfType<Rfc3161TimestampingModule>()
            .Should().ContainSingle();
    }

    [Fact]
    public void Registering_conflicting_timestamping_throws_and_names_both_authorities()
    {
        var builder = new AuditingModuleBuilder();

        builder.UseHashChain(chain => chain.TimestampCheckpoints(
            new Uri("https://first.example.test/timestamp")));

        var act = () => builder.UseHashChain(chain => chain.TimestampCheckpoints(
            new Uri("https://second.example.test/timestamp")));

        act.Should().Throw<LiteBusConfigurationException>()
            .WithMessage("*first.example.test*timestamp*second.example.test*");
    }

    [Fact]
    public void Null_timestamp_options_are_rejected()
    {
        var builder = new AuditingModuleBuilder();

        var act = () => builder.UseHashChain(chain => chain.TimestampCheckpoints(
            (Rfc3161TimestampOptions) null!));

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Disposing_the_signer_leaves_a_caller_supplied_client_undisposed()
    {
        using var handler = new TrackingHandler();
        using var httpClient = new HttpClient(handler, disposeHandler: false);
        var signer = new Rfc3161CheckpointSigner(
            new Rfc3161TimestampOptions(new Uri("https://tsa.example.test/timestamp")),
            httpClient);

        signer.Dispose();
        signer.Dispose();

        handler.Disposed.Should().BeFalse();
    }

    [Fact]
    public async Task Signing_after_disposal_throws_object_disposed()
    {
        using var handler = new TrackingHandler();
        using var httpClient = new HttpClient(handler, disposeHandler: false);
        var signer = new Rfc3161CheckpointSigner(
            new Rfc3161TimestampOptions(new Uri("https://tsa.example.test/timestamp")),
            httpClient);
        signer.Dispose();

        var act = async () => await signer
            .SignAsync(Checkpoint(), CancellationToken.None)
            .ConfigureAwait(false);

        await act.Should().ThrowAsync<ObjectDisposedException>().ConfigureAwait(false);
    }

    [Fact]
    public void The_signer_owned_client_has_no_timeout_of_its_own()
    {
        using var signer = new Rfc3161CheckpointSigner(
            new Rfc3161TimestampOptions(new Uri("https://tsa.example.test/timestamp")));
        var field = typeof(Rfc3161CheckpointSigner)
            .GetField("_httpClient", BindingFlags.NonPublic | BindingFlags.Instance);
        var client = field!.GetValue(signer).Should().BeOfType<HttpClient>().Subject;

        client.Timeout.Should().Be(System.Threading.Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    ///     Builds the timestamping child module registered on a builder.
    /// </summary>
    /// <param name="builder">The builder carrying the timestamping registration.</param>
    /// <returns>The configuration the module built into.</returns>
    private static TestModuleConfiguration BuildTimestampingModule(AuditingModuleBuilder builder)
    {
        var module = builder.CollectSubModules()
            .OfType<Rfc3161TimestampingModule>()
            .Single();
        var configuration = new TestModuleConfiguration();
        module.Build(configuration);

        return configuration;
    }

    /// <summary>
    ///     Builds a checkpoint covering sequence seven.
    /// </summary>
    /// <returns>The checkpoint.</returns>
    private static AuditCheckpoint Checkpoint()
    {
        return new AuditCheckpoint(
            Guid.NewGuid(),
            "orders",
            7,
            7,
            "abcd",
            "sha256-v2",
            AuditCheckpointKind.Regular,
            DateTimeOffset.UtcNow);
    }

    /// <summary>
    ///     Creates a self-signed time-stamping certificate for pinning tests.
    /// </summary>
    /// <returns>The certificate, owned by the caller.</returns>
    private static X509Certificate2 CreateTimestampAuthorityCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(
            "CN=LiteBus Test Timestamp Authority",
            key,
            HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid("1.3.6.1.5.5.7.3.8") },
            true));

        return request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddHours(1));
    }

    /// <summary>
    ///     An HTTP handler that records its disposal.
    /// </summary>
    private sealed class TrackingHandler : HttpMessageHandler
    {
        /// <summary>
        ///     Gets a value indicating whether the handler was disposed.
        /// </summary>
        public bool Disposed { get; private set; }

        /// <summary>
        ///     Answers every request with an empty server error.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The token.</param>
        /// <returns>The response.</returns>
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }

        /// <summary>
        ///     Records disposal.
        /// </summary>
        /// <param name="disposing">Whether managed resources are being disposed.</param>
        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    /// <summary>
    ///     A module configuration capturing dependency registrations.
    /// </summary>
    private sealed class TestModuleConfiguration : IModuleConfiguration
    {
        /// <summary>
        ///     Gets the capturing dependency registry.
        /// </summary>
        public TestDependencyRegistry Registry { get; } = new();

        /// <inheritdoc />
        public IDependencyRegistry DependencyRegistry => Registry;

        /// <inheritdoc />
        public IReadOnlyList<Type> StartupTasks => [];

        /// <inheritdoc />
        public IReadOnlyList<Type> BackgroundServices => [];

        /// <inheritdoc />
        public IReadOnlyList<DiagnosticCheckDescriptor> DiagnosticChecks => [];

        /// <inheritdoc />
        public IReadOnlyList<Action> CompositionValidations => [];

        /// <inheritdoc />
        public void RegisterStartupTask(Type implementationType)
        {
        }

        /// <inheritdoc />
        public void RegisterBackgroundService(Type implementationType)
        {
        }

        /// <inheritdoc />
        public void RegisterDiagnosticCheck(Type implementationType, string name)
        {
        }

        /// <inheritdoc />
        public void RegisterCompositionValidation(Action validate)
        {
        }

        /// <inheritdoc />
        public T GetContext<T>()
            where T : class
        {
            throw new NotSupportedException();
        }

        /// <inheritdoc />
        public void SetContext<T>(T context)
            where T : class
        {
        }

        /// <inheritdoc />
        public bool TryGetContext<T>(out T? context)
            where T : class
        {
            context = null;

            return false;
        }

        /// <inheritdoc />
        public T GetOrCreateContext<T>(Func<T> factory)
            where T : class
        {
            return factory();
        }
    }

    /// <summary>
    ///     A dependency registry capturing registrations in order.
    /// </summary>
    private sealed class TestDependencyRegistry : IDependencyRegistry
    {
        /// <summary>
        ///     The captured descriptors.
        /// </summary>
        private readonly List<DependencyDescriptor> _descriptors = [];

        /// <inheritdoc />
        public int Count => _descriptors.Count;

        /// <inheritdoc />
        public void Register(DependencyDescriptor descriptor)
        {
            _descriptors.Add(descriptor);
        }

        /// <inheritdoc />
        public void RegisterCollection(DependencyDescriptor descriptor)
        {
            _descriptors.Add(descriptor);
        }

        /// <inheritdoc />
        public IEnumerator<DependencyDescriptor> GetEnumerator()
        {
            return _descriptors.GetEnumerator();
        }

        /// <inheritdoc />
        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}
