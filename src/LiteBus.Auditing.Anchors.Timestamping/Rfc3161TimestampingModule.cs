using System;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Auditing.Anchors.Timestamping;

/// <summary>
///     Module that registers the RFC 3161 timestamp settings the checkpoint signer is constructed with.
/// </summary>
/// <remarks>
///     The auditing module owns the checkpoint lifecycle and resolves the signer type recorded through
///     <c>AuditHashChainBuilder.TimestampCheckpoints</c>. That extension registers this module as a child of the
///     auditing module, so the container constructs the signer with the registered
///     <see cref="Rfc3161TimestampOptions" /> instance, including any pinned
///     <see cref="Rfc3161TimestampOptions.TrustedSignerCertificates" />.
/// </remarks>
public sealed class Rfc3161TimestampingModule : IModule
{
    /// <summary>
    ///     Gets the timestamp settings configured by the application.
    /// </summary>
    private readonly Rfc3161TimestampOptions _options;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Rfc3161TimestampingModule" /> class.
    /// </summary>
    /// <param name="options">The timestamp settings configured by the application.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The configured timeout is zero or negative.</exception>
    /// <exception cref="ArgumentException">
    ///     The trusted signer certificates contain a <see langword="null" /> entry, or the hash algorithm is not a
    ///     known hash algorithm.
    /// </exception>
    public Rfc3161TimestampingModule(Rfc3161TimestampOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Rfc3161TimestampOptions.ValidateAuthority(options.Authority);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.Timeout, TimeSpan.Zero);

        foreach (var pinned in options.TrustedSignerCertificates)
        {
            if (pinned is null)
            {
                throw new ArgumentException(
                    "The trusted signer certificates must not contain a null entry.",
                    nameof(options));
            }
        }

        try
        {
            _ = Rfc3161TimestampRequest.CreateFromHash(
                new byte[32],
                options.HashAlgorithm,
                null,
                null,
                options.RequestSignerCertificates,
                null);
        }
        catch (CryptographicException exception)
        {
            throw new ArgumentException(
                $"The timestamp options name the hash algorithm '{options.HashAlgorithm.Name}', which is not a known hash algorithm.",
                nameof(options),
                exception);
        }

        _options = options;
    }

    /// <summary>
    ///     Gets the timestamp settings this module registers.
    /// </summary>
    internal Rfc3161TimestampOptions Options => _options;

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(Rfc3161TimestampOptions),
            _options));
    }
}
