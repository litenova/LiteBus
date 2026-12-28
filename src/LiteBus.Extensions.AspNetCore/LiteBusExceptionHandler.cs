using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LiteBus.Extensions.AspNetCore;

/// <summary>
///     Maps LiteBus mediation exceptions to the same problem responses mediation results write.
/// </summary>
/// <remarks>
///     <para>
///         Handles <see cref="LiteBusMessageDeniedException" /> and <see cref="LiteBusMessageInvalidException" /> by
///         resolving the refusal code through <see cref="IRefusalProblemCatalog" /> and writing the same problem
///         details <see cref="MediationResultHttpExtensions" /> writes for the same refusal, through
///         <see cref="RefusalProblemDetailsFactory" />. Handles <see cref="MessageFaultException" /> as
///         <c>500 Internal Server Error</c>, logged at error level. Every other exception is left for the next
///         handler unless an opt-in on <see cref="LiteBusExceptionHandlerOptions" /> takes it:
///         <see cref="LiteBusExceptionHandlerOptions.HandleRequestBindingFailures" /> answers a
///         <see cref="BadHttpRequestException" /> or a <see cref="JsonException" /> as an invalid refusal, and
///         <see cref="LiteBusExceptionHandlerOptions.HandleUnhandledExceptions" /> answers anything else as a server
///         error.
///     </para>
///     <para>
///         The catalog and rendering options are read from request services, falling back to
///         <see cref="RefusalProblemCatalog.Default" /> and a default instance. When no
///         <see cref="RefusalProblemOptions" /> is registered, the unmapped-code policies fall back to
///         <see cref="LiteBusExceptionHandlerOptions.UnmappedRefusalCode" /> and
///         <see cref="LiteBusExceptionHandlerOptions.UnmappedValidationCode" />. The problem is written through
///         <see cref="IProblemDetailsService" /> when the host registered it with <c>AddProblemDetails</c>;
///         otherwise it is written directly with the same shape. A refusal without a code always uses the outcome
///         default.
///     </para>
/// </remarks>
/// <example>
///     Treat a denied refusal code with no catalog mapping as a server error:
///     <code><![CDATA[
/// services.AddLiteBusExceptionHandler(options =>
/// {
///     options.UnmappedRefusalCode = UnmappedRefusalCode.TreatAsServerError;
/// });
/// ]]></code>
/// </example>
public sealed class LiteBusExceptionHandler : IExceptionHandler
{
    private static readonly Action<ILogger, string?, string?, Exception?> MediationFaultMessage =
        LoggerMessage.Define<string?, string?>(
            LogLevel.Error,
            new EventId(4102, "MediationFault"),
            "Mediation failed with fault {Code}: {Reason}.");

    private readonly LiteBusExceptionHandlerOptions _options;

    private readonly ILogger<LiteBusExceptionHandler> _logger;

    /// <summary>
    ///     Creates a handler that maps mediation exceptions to problem responses.
    /// </summary>
    /// <param name="options">Decides how a denied refusal code with no catalog mapping is answered.</param>
    /// <param name="logger">Records mediation faults and unmapped refusal codes reported as server errors.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="options" /> or <paramref name="logger" /> is <see langword="null" />.
    /// </exception>
    public LiteBusExceptionHandler(LiteBusExceptionHandlerOptions options, ILogger<LiteBusExceptionHandler> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _options = options;
        _logger = logger;
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        if (!TryDescribeRefusal(exception, out var outcome, out var reason, out var code, out var failures)
            && !TryDescribeBindingFailure(exception, out outcome, out reason, out code, out failures)
            && !TryDescribeUnhandledFailure(exception, out outcome, out reason, out code, out failures))
        {
            return false;
        }

        if (outcome == MediationOutcome.Failed)
        {
            MediationFaultMessage(_logger, code, reason, exception);
        }

        var catalog = ResolveCatalog(httpContext);
        var options = ResolveOptions(httpContext);

        var problem = RefusalProblemDetailsFactory.CreateProblemDetails(
            httpContext, outcome, reason, code, failures, catalog, options, _logger, exception);

        if (httpContext.RequestServices.GetService<IProblemDetailsService>() is IProblemDetailsService problemDetails)
        {
            // The problem details service writes the body only; the status line is the handler's to set.
            httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;

            await problemDetails.WriteAsync(
                new ProblemDetailsContext
                {
                    HttpContext = httpContext,
                    Exception = exception,
                    ProblemDetails = problem,
                }).ConfigureAwait(false);

            return true;
        }

        var result = Results.Problem(
            detail: problem.Detail,
            instance: problem.Instance,
            statusCode: problem.Status,
            title: problem.Title,
            type: problem.Type,
            extensions: new Dictionary<string, object?>(problem.Extensions, StringComparer.Ordinal));
        await result.ExecuteAsync(httpContext).ConfigureAwait(false);

        return true;
    }

    private static bool TryDescribeRefusal(
        Exception exception,
        out MediationOutcome outcome,
        out string? reason,
        out string? code,
        out IReadOnlyList<ValidationFailure> failures)
    {
        if (exception is LiteBusMessageDeniedException denied)
        {
            outcome = MediationOutcome.Denied;
            reason = denied.Reason;
            code = denied.Code;
            failures = [];

            return true;
        }

        if (exception is LiteBusMessageInvalidException invalid)
        {
            outcome = MediationOutcome.Invalid;
            failures = invalid.Failures;

            if (failures.Count == 0)
            {
                reason = null;
                code = null;
            }
            else
            {
                reason = string.Join("; ", failures.Select(failure => failure.ToString()));
                code = failures.Count == 1 ? failures[0].Code : null;
            }

            return true;
        }

        if (exception is MessageFaultException fault)
        {
            outcome = MediationOutcome.Failed;
            reason = fault.Reason;
            code = fault.Code;
            failures = [];

            return true;
        }

        outcome = MediationOutcome.Failed;
        reason = null;
        code = null;
        failures = [];

        return false;
    }

    private bool TryDescribeBindingFailure(
        Exception exception,
        out MediationOutcome outcome,
        out string? reason,
        out string? code,
        out IReadOnlyList<ValidationFailure> failures)
    {
        if (_options.HandleRequestBindingFailures
            && (exception is BadHttpRequestException || exception is JsonException))
        {
            outcome = MediationOutcome.Invalid;
            reason = exception.Message;
            code = _options.RequestBindingFailureCode;
            failures = [];

            return true;
        }

        outcome = MediationOutcome.Failed;
        reason = null;
        code = null;
        failures = [];

        return false;
    }

    private bool TryDescribeUnhandledFailure(
        Exception exception,
        out MediationOutcome outcome,
        out string? reason,
        out string? code,
        out IReadOnlyList<ValidationFailure> failures)
    {
        if (_options.HandleUnhandledExceptions)
        {
            outcome = MediationOutcome.Failed;
            reason = _options.IncludeUnhandledExceptionDetails ? exception.Message : null;
            code = _options.UnhandledExceptionCode;
            failures = [];

            return true;
        }

        outcome = MediationOutcome.Failed;
        reason = null;
        code = null;
        failures = [];

        return false;
    }

    private static IRefusalProblemCatalog ResolveCatalog(HttpContext httpContext)
    {
        if (httpContext.RequestServices.GetService<IRefusalProblemCatalog>() is IRefusalProblemCatalog registered)
        {
            return registered;
        }

        return RefusalProblemCatalog.Default;
    }

    private RefusalProblemOptions ResolveOptions(HttpContext httpContext)
    {
        if (httpContext.RequestServices.GetService<RefusalProblemOptions>() is RefusalProblemOptions registered)
        {
            // The unhandled-exception detail opt-in is an explicit request to write the exception message, so it
            // rounds the registered fault-reason opt-in up instead of being overridden by a registration that never
            // considered it. The registered instance is shared, so the merge copies it rather than mutating it.
            if (!_options.IncludeUnhandledExceptionDetails || registered.IncludeFaultReason)
            {
                return registered;
            }

            return new RefusalProblemOptions
            {
                TypeFormatter = registered.TypeFormatter,
                ValidationErrors = registered.ValidationErrors,
                Enricher = registered.Enricher,
                UnmappedRefusalCode = registered.UnmappedRefusalCode,
                UnmappedValidationCode = registered.UnmappedValidationCode,
                IncludeRefusalCode = registered.IncludeRefusalCode,
                IncludeFaultReason = true,
            };
        }

        return new RefusalProblemOptions
        {
            UnmappedRefusalCode = _options.UnmappedRefusalCode,
            UnmappedValidationCode = _options.UnmappedValidationCode,
            IncludeFaultReason = _options.IncludeUnhandledExceptionDetails
        };
    }
}
