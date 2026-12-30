using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Declares the idempotency position of a message: keyed, so a repeat is recognised and not applied twice, or
///     deliberately exempt.
/// </summary>
/// <remarks>
///     The two positions are separate types, so a declaration cannot hold a key and an exemption together. Match on
///     <see cref="KeyedIdempotencyDeclaration" /> and <see cref="IdempotencyExemptDeclaration" /> to tell them apart.
///     Declare with <c>IIdempotencyDefinition&lt;TMessage&gt;</c> in a definition class beside the message. An exempt
///     declaration satisfies <c>RequireDeclaration&lt;IdempotencyDeclaration&gt;()</c> and passes the idempotency
///     shortcut untouched, as does <c>declarations.Exempt&lt;IdempotencyDeclaration&gt;(rationale)</c>.
/// </remarks>
/// <example>
///     <code><![CDATA[
/// public sealed class ApplyPaymentCommandDefinition : IIdempotencyDefinition<ApplyPaymentCommand>
/// {
///     public IdempotencyDeclaration Idempotency =>
///         IdempotencyDeclaration.KeyedBy<ApplyPaymentCommand>(command => command.PaymentId.ToString())
///             with { Scope = "payments" };
/// }
///
/// public sealed class RenameVaultCommandDefinition : IIdempotencyDefinition<RenameVaultCommand>
/// {
///     public IdempotencyDeclaration Idempotency =>
///         IdempotencyDeclaration.Exempt("Renaming to the same name twice leaves the same state.");
/// }
/// ]]></code>
/// </example>
public abstract record IdempotencyDeclaration
{
    /// <summary>
    ///     Creates the base idempotency declaration. The hierarchy is closed to the two positions LiteBus defines.
    /// </summary>
    internal IdempotencyDeclaration()
    {
    }

    /// <summary>
    ///     Gets a value indicating whether mediating the message claims an idempotency key.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> for <see cref="KeyedIdempotencyDeclaration" />; <see langword="false" /> for
    ///     <see cref="IdempotencyExemptDeclaration" />.
    /// </value>
    public abstract bool RequiresIdempotency { get; }

    /// <summary>
    ///     Creates a declaration whose key is projected from a message of a known type.
    /// </summary>
    /// <typeparam name="TMessage">The message type the selector reads.</typeparam>
    /// <param name="keySelector">Projects the idempotency key from the message.</param>
    /// <returns>The keyed declaration.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="keySelector" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     The cast inside is safe because a declaration only ever reaches messages assignable to the type it was
    ///     declared for.
    /// </remarks>
    public static KeyedIdempotencyDeclaration KeyedBy<TMessage>(Func<TMessage, string> keySelector)
        where TMessage : notnull
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        return new KeyedIdempotencyDeclaration(message => keySelector((TMessage) message));
    }

    /// <summary>
    ///     Creates a declaration whose key an earlier pipeline stage supplies through the execution context.
    /// </summary>
    /// <returns>The keyed declaration.</returns>
    /// <remarks>
    ///     Use this when deriving the key needs services, such as verifying a signature or parsing a payload. A guard
    ///     performs that work and stores a <see cref="SuppliedIdempotencyKey" /> in <see cref="IExecutionContext.Data" />;
    ///     guards run before shortcuts, so the key is present when idempotency asks for it. A message that reaches the
    ///     shortcut with no key in context is reported as a configuration fault instead of falling back to a generated
    ///     key.
    /// </remarks>
    /// <example>
    ///     <code><![CDATA[
    /// public sealed class ProcessorWebhookCommandDefinition : IIdempotencyDefinition<ProcessorWebhookCommand>
    /// {
    ///     public IdempotencyDeclaration Idempotency =>
    ///         IdempotencyDeclaration.KeyedByContext() with { Scope = "processor-webhook" };
    /// }
    ///
    /// public sealed class VerifyProcessorWebhookGuard : ICommandGuard<ProcessorWebhookCommand>
    /// {
    ///     public async Task<Verdict> DecideAsync(ProcessorWebhookCommand message, CancellationToken cancellationToken = default)
    ///     {
    ///         var verified = await _verifier.VerifyAsync(message.RawBody, message.SignatureHeader, cancellationToken);
    ///
    ///         if (verified is null)
    ///         {
    ///             return Verdict.Deny("the webhook signature did not verify");
    ///         }
    ///
    ///         _context.Data.Set(new SuppliedIdempotencyKey(verified.EventId));
    ///         return Verdict.Allow;
    ///     }
    /// }
    /// ]]></code>
    /// </example>
    public static KeyedIdempotencyDeclaration KeyedByContext()
    {
        return KeyedIdempotencyDeclaration.ForSuppliedKey();
    }

    /// <summary>
    ///     Creates a declaration for a message that is deliberately exempt from idempotency.
    /// </summary>
    /// <param name="rationale">The recorded reason a repeat of the message needs no recognition.</param>
    /// <returns>The exempt declaration.</returns>
    /// <exception cref="ArgumentException"><paramref name="rationale" /> is null or whitespace.</exception>
    public static IdempotencyExemptDeclaration Exempt(string rationale)
    {
        return new IdempotencyExemptDeclaration(rationale);
    }
}
