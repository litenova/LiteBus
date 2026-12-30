using System;
using Amazon;
using Amazon.Runtime;
using Amazon.SQS;
using LiteBus.Runtime.Abstractions;
using LiteBus.Transport.Abstractions;
using LiteBus.Transport.AwsSqs.Exceptions;

namespace LiteBus.Transport.AwsSqs;

/// <summary>
///     Registers AWS SQS transport services implementing <see cref="ITransportPublisher" /> and
///     <see cref="IMessageConsumer" />.
/// </summary>
/// <example>
///     Register the AWS SQS transport at composition:
///     <code>
///         builder.AddAwsSqsTransport(new AwsSqsTransportOptions { Region = "eu-west-1" });
///     </code>
/// </example>
public sealed class AwsSqsTransportModule : IModule
{
    private readonly AwsSqsTransportOptions _options;

    /// <summary>
    ///     Creates an AWS SQS transport module from validated transport options.
    /// </summary>
    /// <param name="options">Transport settings configured by the application.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">Only one of the access key and secret key is supplied.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A polling, visibility, or backoff setting is outside its valid range.</exception>
    public AwsSqsTransportModule(AwsSqsTransportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ValidateOptions(options);
        _options = options;
    }

    /// <summary>
    ///     Validates SQS credentials, polling, visibility, and retry settings before module composition.
    /// </summary>
    /// <remarks>
    ///     Region and service URL are optional. When both are unset, the AWS SDK resolves the region from
    ///     environment variables, the shared configuration file, or instance metadata.
    /// </remarks>
    /// <param name="options">Transport settings to validate.</param>
    private static void ValidateOptions(AwsSqsTransportOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.AccessKey) != string.IsNullOrWhiteSpace(options.SecretKey))
        {
            throw new ArgumentException("AccessKey and SecretKey must either both be supplied or both be omitted.", nameof(options));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(options.LongPollWaitTimeSeconds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.LongPollWaitTimeSeconds, 20);
        ArgumentOutOfRangeException.ThrowIfNegative(options.VisibilityTimeoutSeconds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.VisibilityTimeoutSeconds, 43_200);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.RequeueVisibilityTimeoutSeconds, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.RequeueVisibilityTimeoutSeconds, 43_200);
        ArgumentOutOfRangeException.ThrowIfLessThan(
            options.MaxRequeueVisibilityTimeoutSeconds,
            options.RequeueVisibilityTimeoutSeconds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.MaxRequeueVisibilityTimeoutSeconds, 43_200);
        ValidateMultiplier(options.RequeueBackoffMultiplier, nameof(options.RequeueBackoffMultiplier));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.PollBackoffInitial, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.PollBackoffMax, options.PollBackoffInitial);
        ValidateMultiplier(options.PollBackoffMultiplier, nameof(options.PollBackoffMultiplier));
    }

    private static void ValidateMultiplier(double multiplier, string parameterName)
    {
        if (!double.IsFinite(multiplier) || multiplier < 1)
        {
            throw new ArgumentOutOfRangeException(parameterName, multiplier, "Backoff multipliers must be finite and at least one.");
        }
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Runs first so a second transport module in the composition is refused with a message naming both modules.
        TransportMetricsRegistration.RegisterIfNeeded(configuration, "sqs", GetType());

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(AwsSqsTransportOptions),
            _options));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IAmazonSQS),
            static serviceProvider =>
            {
                var options = serviceProvider.GetService(typeof(AwsSqsTransportOptions))
                                  as AwsSqsTransportOptions ??
                              throw new InvalidOperationException($"{nameof(AwsSqsTransportOptions)} is not registered.");

                var config = new AmazonSQSConfig();

                if (!string.IsNullOrWhiteSpace(options.ServiceUrl))
                {
                    config.ServiceURL = options.ServiceUrl;
                }
                else if (!string.IsNullOrWhiteSpace(options.Region))
                {
                    config.RegionEndpoint = RegionEndpoint.GetBySystemName(options.Region);
                }

                try
                {
                    if (!string.IsNullOrWhiteSpace(options.AccessKey) && !string.IsNullOrWhiteSpace(options.SecretKey))
                    {
                        var credentials = new BasicAWSCredentials(options.AccessKey, options.SecretKey);
                        return new AmazonSQSClient(credentials, config);
                    }

                    return new AmazonSQSClient(config);
                }
                catch (AmazonClientException exception)
                {
                    throw new AwsSqsTransportConfigurationException(
                        "The AWS SQS client could not be created from the configured options. When neither " +
                        "ServiceUrl nor Region is set, the AWS SDK resolves the region from environment " +
                        "variables, the shared configuration file, or instance metadata.",
                        exception);
                }
            },
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransportCircuitBreakerRegistry),
            static _ => new TransportCircuitBreakerRegistry(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransportPublisher),
            typeof(SqsPublisher),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IMessageConsumer),
            typeof(SqsConsumer)));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(AwsSqsConnectivityDiagnosticCheck),
            typeof(AwsSqsConnectivityDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(
            typeof(AwsSqsConnectivityDiagnosticCheck),
            "transport.sqs.connectivity");
    }
}
