using System;
using System.Linq;
using LiteBus.Auditing;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Auditing.Anchors.Timestamping;

/// <summary>
///     Registers RFC 3161 timestamp checkpoint signing through <see cref="AuditHashChainBuilder" />.
/// </summary>
public static class AuditHashChainBuilderTimestampingExtensions
{
    /// <summary>
    ///     Signs every cut checkpoint with a time-stamp token from the given authority.
    /// </summary>
    /// <param name="builder">The audit hash chain builder.</param>
    /// <param name="authority">
    ///     The time-stamping authority the signer posts timestamp queries to. Must be an absolute HTTP or
    ///     HTTPS URI.
    /// </param>
    /// <returns>The audit hash chain builder for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="authority" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="authority" /> is not an absolute HTTP or HTTPS URI.
    /// </exception>
    /// <exception cref="LiteBusConfigurationException">
    ///     Timestamping was already registered with different options.
    /// </exception>
    /// <remarks>
    ///     Registers <see cref="Rfc3161CheckpointSigner" /> and a <see cref="Rfc3161TimestampOptions" /> instance
    ///     built from the authority, so the signer reads the authority from the registered options and returns
    ///     the issued token as the checkpoint signature. The timestamp sits beside the log signature and witness
    ///     cosignatures. Registering twice with the same authority adds the signer and the options once.
    /// </remarks>
    public static AuditHashChainBuilder TimestampCheckpoints(
        this AuditHashChainBuilder builder,
        Uri authority)
    {
        ArgumentNullException.ThrowIfNull(builder);
        Rfc3161TimestampOptions.ValidateAuthority(authority);

        return TimestampCheckpoints(builder, new Rfc3161TimestampOptions(authority));
    }

    /// <summary>
    ///     Signs every cut checkpoint with a time-stamp token using the given timestamp settings.
    /// </summary>
    /// <param name="builder">The audit hash chain builder.</param>
    /// <param name="options">
    ///     The time-stamping authority and token settings, including any pinned
    ///     <see cref="Rfc3161TimestampOptions.TrustedSignerCertificates" /> verification trusts.
    /// </param>
    /// <returns>The audit hash chain builder for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">The configured timeout is zero or negative.</exception>
    /// <exception cref="ArgumentException">
    ///     The trusted signer certificates contain a <see langword="null" /> entry, or the hash algorithm is not a
    ///     known hash algorithm.
    /// </exception>
    /// <exception cref="LiteBusConfigurationException">
    ///     Timestamping was already registered with different options.
    /// </exception>
    /// <remarks>
    ///     Registers the options instance with <see cref="Rfc3161TimestampingModule" /> before recording
    ///     <see cref="Rfc3161CheckpointSigner" />, so the container constructs the signer with these settings and
    ///     verification can pin the authority certificates. Registering twice with identical options is a no-op;
    ///     registering twice with different options fails composition and names both authorities.
    /// </remarks>
    public static AuditHashChainBuilder TimestampCheckpoints(
        this AuditHashChainBuilder builder,
        Rfc3161TimestampOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);

        var module = new Rfc3161TimestampingModule(options);

        var existing = builder.Owner.CollectSubModules()
            .OfType<Rfc3161TimestampingModule>()
            .FirstOrDefault();

        if (existing is not null)
        {
            if (OptionsEqual(existing.Options, options))
            {
                return builder.SignCheckpointsWith<Rfc3161CheckpointSigner>();
            }

            throw new LiteBusConfigurationException(
                "TimestampCheckpoints was called twice with different RFC 3161 timestamp options: " +
                $"'{existing.Options.Authority}' and '{options.Authority}'. " +
                "Register timestamping once, or keep the first registration and remove the second call.");
        }

        builder.Owner.RegisterChildModule(module);

        return builder.SignCheckpointsWith<Rfc3161CheckpointSigner>();
    }

    /// <summary>
    ///     Determines whether two timestamp option instances carry identical settings.
    /// </summary>
    /// <param name="left">The first timestamp options to compare.</param>
    /// <param name="right">The second timestamp options to compare.</param>
    /// <returns>
    ///     <see langword="true" /> when the authority, timeout, hash algorithm, certificate request flag, and
    ///     pinned certificates all match; otherwise, <see langword="false" />.
    /// </returns>
    private static bool OptionsEqual(Rfc3161TimestampOptions left, Rfc3161TimestampOptions right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (!Equals(left.Authority, right.Authority) ||
            left.Timeout != right.Timeout ||
            left.HashAlgorithm != right.HashAlgorithm ||
            left.RequestSignerCertificates != right.RequestSignerCertificates ||
            left.TrustedSignerCertificates.Count != right.TrustedSignerCertificates.Count)
        {
            return false;
        }

        for (var index = 0; index < left.TrustedSignerCertificates.Count; index++)
        {
            var pinnedLeft = left.TrustedSignerCertificates[index];
            var pinnedRight = right.TrustedSignerCertificates[index];

            if (pinnedLeft is null || pinnedRight is null ||
                !pinnedLeft.RawData.AsSpan().SequenceEqual(pinnedRight.RawData))
            {
                return false;
            }
        }

        return true;
    }
}
