using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Declares that a message must not be applied twice, and how to recognise a repeat.
/// </summary>
/// <remarks>
///     <para>
///         The key is what makes a repeat recognisable. It has to come from the message rather than from the clock or a
///         counter, because two deliveries of the same intent are the same message and nothing else about them is
///         stable.
///     </para>
///     <para>
///         The selector runs once per mediation, so keep it a pure projection: read fields off the message and format
///         them. It cannot resolve services, because a declaration is created once at registration and takes no
///         dependencies. Anything needing a lookup belongs in a guard, which declares
///         <see cref="IdempotencyDeclaration.KeyedByContext" /> and hands the key forward through
///         <see cref="IExecutionContext.Data" /> as a <see cref="SuppliedIdempotencyKey" />.
///     </para>
///     <para>
///         Create it through <see cref="IdempotencyDeclaration.KeyedBy{TMessage}" /> or
///         <see cref="IdempotencyDeclaration.KeyedByContext" />.
///     </para>
/// </remarks>
/// <example>
///     <code><![CDATA[
/// public sealed class ApplyPaymentCommandDefinition : IIdempotencyDefinition<ApplyPaymentCommand>
/// {
///     public IdempotencyDeclaration Idempotency =>
///         IdempotencyDeclaration.KeyedBy<ApplyPaymentCommand>(command => command.PaymentId.ToString())
///             with { Scope = "payments" };
/// }
/// ]]></code>
/// </example>
public sealed record KeyedIdempotencyDeclaration : IdempotencyDeclaration
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="KeyedIdempotencyDeclaration" /> class.
    /// </summary>
    /// <param name="keySelector">Projects the idempotency key from the message.</param>
    /// <exception cref="ArgumentNullException"><paramref name="keySelector" /> is <see langword="null" />.</exception>
    public KeyedIdempotencyDeclaration(Func<object, string> keySelector)
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        KeySelector = keySelector;
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="KeyedIdempotencyDeclaration" /> class whose key is supplied by a
    ///     pipeline stage rather than projected from the message.
    /// </summary>
    private KeyedIdempotencyDeclaration()
    {
    }

    /// <inheritdoc />
    public override bool RequiresIdempotency => true;

    /// <summary>
    ///     Gets the projection from the message to its idempotency key.
    /// </summary>
    /// <value>
    ///     The selector, or <see langword="null" /> when the declaration was created by
    ///     <see cref="IdempotencyDeclaration.KeyedByContext" /> and the key is supplied through the execution context
    ///     instead.
    /// </value>
    public Func<object, string>? KeySelector { get; init; }

    /// <summary>
    ///     Gets the projection from the message to the fingerprint that distinguishes its content.
    /// </summary>
    /// <value>
    ///     The selector, or <see langword="null" /> when the declaration carries no fingerprint and any repeat of the
    ///     key is answered as already applied. Set it through <see cref="WithFingerprint{TMessage}" />.
    /// </value>
    /// <remarks>
    ///     The fingerprint answers the question the key alone cannot: is this delivery the same request, or a
    ///     different request reusing the key. An HTTP client that retries a payment with the same idempotency key but
    ///     a changed amount is not repeating the first request, and answering it from the stored record would report
    ///     the wrong payment as done. The store keeps the fingerprint the first delivery claimed with and denies a
    ///     repeat whose fingerprint differs, so the caller learns the key is taken rather than receiving another
    ///     request's answer.
    /// </remarks>
    public Func<object, string>? FingerprintSelector { get; init; }

    /// <summary>
    ///     Gets the prefix that separates this message's keys from every other message's.
    /// </summary>
    /// <value>
    ///     The scope, or <see langword="null" /> to use the message type's full name. Set it when two message types
    ///     share one key space on purpose, such as a command and the event that replays it. A blank scope is rejected
    ///     when the key is resolved, because every command with a blank scope would share one key space.
    /// </value>
    public string? Scope { get; init; }

    /// <summary>
    ///     Gets a value indicating whether a repeat replays the result the first attempt produced.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> to replay the stored result, which requires the result to be serializable.
    ///     <see langword="false" /> (the default) to answer a repeat without a value, which is all a message producing
    ///     no result needs.
    /// </value>
    /// <remarks>
    ///     Replaying costs a serialized copy of every result in the store, and makes the store hold data the message
    ///     produced rather than only the fact that it ran. Turn it on for a message whose caller needs the same answer
    ///     twice, such as an endpoint a client retries; leave it off for a redelivered message nobody is waiting on. A
    ///     declaration created by <see cref="IdempotencyDeclaration.KeyedByContext" /> that replays results should also
    ///     set a fingerprint through <see cref="WithFingerprint{TMessage}" />: without one, any repeat of the key is
    ///     answered with the stored result, even a different request reusing a predictable key.
    /// </remarks>
    public bool ReplayResult { get; init; }

    /// <summary>
    ///     Gets the predicate that decides whether a succeeded mediation should release its idempotency claim instead
    ///     of marking the key applied.
    /// </summary>
    /// <value>
    ///     The predicate over the mediation result, or <see langword="null" /> when every succeeded mediation marks
    ///     its key applied. Set it through <see cref="ReleaseClaimWhen{TResult}" />.
    /// </value>
    /// <remarks>
    ///     Use this when a handler must commit durable state and return a normal result indicating a transient outcome
    ///     (such as an unanswered external gateway timeout or a busy concurrency gate), without locking the
    ///     idempotency key to that transient result forever. When the predicate returns <see langword="true" />,
    ///     LiteBus skips payload serialization and releases the claim while still committing the unit of work.
    /// </remarks>
    public Func<object?, bool>? ReleaseClaimPredicate { get; init; }

    /// <summary>
    ///     Returns a copy of this declaration that fingerprints the message content.
    /// </summary>
    /// <typeparam name="TMessage">The message type the selector reads.</typeparam>
    /// <param name="fingerprintSelector">Projects the content fingerprint from the message.</param>
    /// <returns>A declaration that claims with the projected fingerprint.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="fingerprintSelector" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     The cast inside is safe because a declaration only ever reaches messages assignable to the type it was
    ///     declared for. The fingerprint travels with the claim: the first delivery stores it, a repeat with a matching
    ///     fingerprint is answered as already applied, and a repeat with a different one is denied with
    ///     <see cref="IdempotencyRefusalCodes.FingerprintMismatch" />. A declaration without a fingerprint keeps the old
    ///     behavior, where any repeat of the key is answered as already applied.
    /// </remarks>
    /// <example>
    ///     <code><![CDATA[
    /// public sealed class ApplyPaymentCommandDefinition : IIdempotencyDefinition<ApplyPaymentCommand>
    /// {
    ///     public IdempotencyDeclaration Idempotency =>
    ///         IdempotencyDeclaration.KeyedBy<ApplyPaymentCommand>(command => command.PaymentId.ToString())
    ///             .WithFingerprint<ApplyPaymentCommand>(command => $"{command.Amount}:{command.Currency}");
    /// }
    /// ]]></code>
    /// </example>
    public KeyedIdempotencyDeclaration WithFingerprint<TMessage>(Func<TMessage, string> fingerprintSelector)
        where TMessage : notnull
    {
        ArgumentNullException.ThrowIfNull(fingerprintSelector);
        return this with { FingerprintSelector = message => fingerprintSelector((TMessage) message) };
    }

    /// <summary>
    ///     Returns a copy of this declaration that releases the idempotency claim on a succeeded mediation when the
    ///     result satisfies <paramref name="predicate" />.
    /// </summary>
    /// <typeparam name="TResult">The result type or interface the predicate inspects.</typeparam>
    /// <param name="predicate">
    ///     Returns <see langword="true" /> when the mediation result represents a transient outcome whose claim should
    ///     be released so a retry can run again.
    /// </param>
    /// <returns>A declaration that evaluates <paramref name="predicate" /> before settling a succeeded claim.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="predicate" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     The wrapper checks <c>result is TResult</c> before invoking <paramref name="predicate" />, so a
    ///     <see langword="null" /> result or a result that does not implement <typeparamref name="TResult" /> evaluates
    ///     to <see langword="false" /> rather than throwing. This lets a family-wide default declaration match a shared
    ///     result marker interface across many commands.
    /// </remarks>
    public KeyedIdempotencyDeclaration ReleaseClaimWhen<TResult>(Func<TResult, bool> predicate)
        where TResult : notnull
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return this with { ReleaseClaimPredicate = result => result is TResult typed && predicate(typed) };
    }

    /// <summary>
    ///     Creates a declaration whose key a pipeline stage supplies through the execution context.
    /// </summary>
    /// <returns>The declaration with no key selector.</returns>
    internal static KeyedIdempotencyDeclaration ForSuppliedKey()
    {
        return new KeyedIdempotencyDeclaration();
    }
}
