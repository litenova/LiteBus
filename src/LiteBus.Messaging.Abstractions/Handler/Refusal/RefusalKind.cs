namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     The coarse kinds of refusal, used for default mappings on every transport.
/// </summary>
/// <remarks>
///     The set is closed to the five kinds declared here, so every transport classifies a refusal the same way. A fault is never a kind: a configuration or dependency failure ends the mediation as <see cref="MediationOutcome.Failed" /> with a fault code, while a refusal is an expected end the caller can act on.
/// </remarks>
public abstract record RefusalKind
{
    /// <summary>
    ///     Restricts derivation to the nested kinds in this type.
    /// </summary>
    internal RefusalKind()
    {
    }

    /// <summary>
    ///     Gets the refusal kind for a denial by the pipeline.
    /// </summary>
    /// <value>The shared <see cref="DeniedKind" /> instance.</value>
    public static DeniedKind Denied { get; } = new();

    /// <summary>
    ///     Gets the refusal kind for input the validators rejected.
    /// </summary>
    /// <value>The shared <see cref="InvalidKind" /> instance.</value>
    public static InvalidKind Invalid { get; } = new();

    /// <summary>
    ///     Gets the refusal kind for a state conflict such as a concurrency or idempotency collision.
    /// </summary>
    /// <value>The shared <see cref="ConflictKind" /> instance.</value>
    public static ConflictKind Conflict { get; } = new();

    /// <summary>
    ///     Gets the refusal kind for a missing resource.
    /// </summary>
    /// <value>The shared <see cref="NotFoundKind" /> instance.</value>
    public static NotFoundKind NotFound { get; } = new();

    /// <summary>
    ///     Gets the refusal kind for a refusal caused by a temporarily unavailable dependency.
    /// </summary>
    /// <value>The shared <see cref="UnavailableKind" /> instance.</value>
    public static UnavailableKind Unavailable { get; } = new();

    /// <summary>
    ///     The kind of a refusal produced when a guard or policy denied the message.
    /// </summary>
    public sealed record DeniedKind : RefusalKind;

    /// <summary>
    ///     The kind of a refusal produced when validators rejected the message.
    /// </summary>
    public sealed record InvalidKind : RefusalKind;

    /// <summary>
    ///     The kind of a refusal produced by a state conflict, such as a concurrency or idempotency collision.
    /// </summary>
    public sealed record ConflictKind : RefusalKind;

    /// <summary>
    ///     The kind of a refusal produced when the message targets a missing resource.
    /// </summary>
    public sealed record NotFoundKind : RefusalKind;

    /// <summary>
    ///     The kind of a refusal produced when a dependency the mediation needs is temporarily unavailable.
    /// </summary>
    public sealed record UnavailableKind : RefusalKind;
}
