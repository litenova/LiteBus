namespace LiteBus.Extensions.AspNetCore;

/// <summary>
///     Options for mapping LiteBus mediation exceptions to problem responses.
/// </summary>
/// <remarks>
///     <para>
///         When request services hold a <see cref="RefusalProblemOptions" /> instance, its unmapped-code policies govern
///         the exception path. These policies apply only when none is registered.
///     </para>
/// </remarks>
public sealed class LiteBusExceptionHandlerOptions
{
    /// <summary>
    ///     Gets or sets how a refusal code with no catalog mapping is answered.
    /// </summary>
    /// <value>The default is <see cref="UnmappedRefusalCode.UseFallback" />.</value>
    public UnmappedRefusalCode UnmappedRefusalCode { get; set; } = UnmappedRefusalCode.UseFallback;

    /// <summary>
    ///     Gets or sets how an invalid result's validation code with no catalog mapping is answered.
    /// </summary>
    /// <value>The default is <see cref="UnmappedValidationCode.UseFallback" />.</value>
    public UnmappedValidationCode UnmappedValidationCode { get; set; } = UnmappedValidationCode.UseFallback;

    /// <summary>
    ///     Gets or sets a value indicating whether request binding failures are answered as invalid refusals.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> answers a <see cref="Microsoft.AspNetCore.Http.BadHttpRequestException" /> or a
    ///     <see cref="System.Text.Json.JsonException" /> as a <c>422 Unprocessable Content</c> problem with
    ///     <see cref="RequestBindingFailureCode" /> under the default catalog, which maps the <c>validation.*</c>
    ///     prefix to 422; <see langword="false" /> leaves the failure for the next handler. The default is
    ///     <see langword="false" />.
    /// </value>
    public bool HandleRequestBindingFailures { get; set; }

    /// <summary>
    ///     Gets or sets the refusal code answered for a request binding failure.
    /// </summary>
    /// <value>The default is <c>validation.invalid-input</c>.</value>
    public string RequestBindingFailureCode { get; set; } = "validation.invalid-input";

    /// <summary>
    ///     Gets or sets a value indicating whether unhandled exceptions are answered as server errors.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> answers any other exception as a <c>500 Internal Server Error</c> problem with
    ///     <see cref="UnhandledExceptionCode" />; <see langword="false" /> leaves it for the next handler. The
    ///     default is <see langword="false" />.
    /// </value>
    public bool HandleUnhandledExceptions { get; set; }

    /// <summary>
    ///     Gets or sets the fault code answered for an unhandled exception.
    /// </summary>
    /// <value>The default is <c>internal-error</c>.</value>
    public string UnhandledExceptionCode { get; set; } = "internal-error";

    /// <summary>
    ///     Gets or sets a value indicating whether an unhandled exception problem carries the exception message.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> writes the exception message as the problem detail; <see langword="false" />
    ///     writes the generic server-error detail instead, so internals never leak to callers. The default is
    ///     <see langword="false" />.
    /// </value>
    public bool IncludeUnhandledExceptionDetails { get; set; }
}
