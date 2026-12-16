using System;
using System.Threading;
using LiteBus.Auditing.Abstractions;
using System.Threading.Tasks;

namespace LiteBus.Auditing.Engine;

/// <summary>
///     Verifies one audit chain segment against its checkpoints.
/// </summary>
internal interface IAuditVerifier
{
    /// <summary>
    ///     Verifies one segment, streaming records by pages and comparing against every configured source.
    /// </summary>
    /// <param name="request">The segment and the thresholds to verify it with.</param>
    /// <param name="cancellationToken">The token used to cancel the verification.</param>
    /// <returns>Every break found, the head, and one comparison per source.</returns>
    ValueTask<AuditChainVerification> VerifyAsync(
        AuditChainVerificationRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Verifies only the records after one trusted checkpoint, comparing the document at the trusted
    ///     sequence against the checkpoint hash and verifying the named checkpoint signatures.
    /// </summary>
    /// <param name="segment">The segment to verify.</param>
    /// <param name="trustedCheckpoint">The stored checkpoint the caller named as the trust anchor.</param>
    /// <param name="cancellationToken">The token used to cancel the verification.</param>
    /// <returns>Every break found after the trusted sequence, and one comparison per source.</returns>
    ValueTask<AuditChainVerification> VerifyFromAsync(
        string segment,
        AuditCheckpoint trustedCheckpoint,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(trustedCheckpoint);

        return VerifyAsync(
            new AuditChainVerificationRequest(segment, trustedCheckpoint.Sequence),
            cancellationToken);
    }
}
