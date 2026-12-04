using System.Text.Json;
using LiteBus.Extensions.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Extensions.UnitTests;

/// <summary>
///     Verifies the opt-in binding and unhandled exception handling of the exception handler.
/// </summary>
public sealed class ExceptionHandlerTests
{
    /// <summary>
    ///     Verifies a binding failure reaches the next handler when binding handling is off.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task BindingFailure_when_disabled_should_leave_for_next_handler()
    {
        var (handler, context) = CreateHandler();

        var handled = await handler
            .TryHandleAsync(context, new BadHttpRequestException("The request body was malformed."), CancellationToken.None)
            .ConfigureAwait(false);

        handled.Should().BeFalse();
        context.Response.StatusCode.Should().Be(200);
    }

    /// <summary>
    ///     Verifies a binding failure becomes a 400 problem with the configured code when binding handling is on.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task BindingFailure_when_enabled_should_answer_400_with_configured_code()
    {
        var (handler, context) = CreateHandler(options =>
        {
            options.HandleRequestBindingFailures = true;
            options.RequestBindingFailureCode = "shop.binding-failed";
        });

        var handled = await handler
            .TryHandleAsync(context, new BadHttpRequestException("The request body was malformed."), CancellationToken.None)
            .ConfigureAwait(false);

        handled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        var body = await ReadBodyAsync(context).ConfigureAwait(false);
        body.Should().Contain("shop.binding-failed");
    }

    /// <summary>
    ///     Verifies malformed JSON becomes a 400 problem with the default binding failure code.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task BindingFailure_when_json_is_malformed_should_answer_400_with_default_code()
    {
        var (handler, context) = CreateHandler(options => options.HandleRequestBindingFailures = true);

        var handled = await handler
            .TryHandleAsync(context, new JsonException("Malformed JSON."), CancellationToken.None)
            .ConfigureAwait(false);

        handled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        var body = await ReadBodyAsync(context).ConfigureAwait(false);
        body.Should().Contain("validation.invalid-input");
    }

    /// <summary>
    ///     Verifies a binding failure keeps its invalid answer when unhandled handling is on too.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task BindingFailure_when_binding_and_unhandled_are_on_should_answer_binding()
    {
        var (handler, context) = CreateHandler(options =>
        {
            options.HandleRequestBindingFailures = true;
            options.HandleUnhandledExceptions = true;
        });

        var handled = await handler
            .TryHandleAsync(context, new BadHttpRequestException("The request body was malformed."), CancellationToken.None)
            .ConfigureAwait(false);

        handled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
    }

    /// <summary>
    ///     Verifies an unhandled exception reaches the next handler when unhandled handling is off.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task Unhandled_when_disabled_should_leave_for_next_handler()
    {
        var (handler, context) = CreateHandler();

        var handled = await handler
            .TryHandleAsync(context, new InvalidOperationException("Order pipeline exploded."), CancellationToken.None)
            .ConfigureAwait(false);

        handled.Should().BeFalse();
        context.Response.StatusCode.Should().Be(200);
    }

    /// <summary>
    ///     Verifies an unhandled exception becomes a 500 problem without the exception message by default.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task Unhandled_when_enabled_without_details_should_answer_500_without_message()
    {
        var (handler, context) = CreateHandler(options => options.HandleUnhandledExceptions = true);

        var handled = await handler
            .TryHandleAsync(context, new InvalidOperationException("Order pipeline exploded."), CancellationToken.None)
            .ConfigureAwait(false);

        handled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        var body = await ReadBodyAsync(context).ConfigureAwait(false);
        body.Should().Contain("internal-error");
        body.Should().Contain("Internal server error");
        body.Should().NotContain("Order pipeline exploded.");
    }

    /// <summary>
    ///     Verifies an unhandled exception becomes a 500 problem carrying the exception message when details are on.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task Unhandled_when_enabled_with_details_should_answer_500_with_message()
    {
        var (handler, context) = CreateHandler(options =>
        {
            options.HandleUnhandledExceptions = true;
            options.IncludeUnhandledExceptionDetails = true;
        });

        var handled = await handler
            .TryHandleAsync(context, new InvalidOperationException("Order pipeline exploded."), CancellationToken.None)
            .ConfigureAwait(false);

        handled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        var body = await ReadBodyAsync(context).ConfigureAwait(false);
        body.Should().Contain("internal-error");
        body.Should().Contain("Order pipeline exploded.");
    }

    /// <summary>
    ///     Creates a handler with an empty problem catalog and a memory response body.
    /// </summary>
    /// <param name="configure">The handler option changes, when any.</param>
    /// <returns>The handler and the HTTP context it writes to.</returns>
    private static (LiteBusExceptionHandler Handler, DefaultHttpContext Context) CreateHandler(
        Action<LiteBusExceptionHandlerOptions>? configure = null)
    {
        var options = new LiteBusExceptionHandlerOptions();
        configure?.Invoke(options);

        var services = new StubServiceProvider();
        services.Add(typeof(IRefusalProblemCatalog), new RefusalProblemCatalog());
        services.Add(typeof(RefusalProblemOptions), new RefusalProblemOptions());
        services.Add(typeof(ILoggerFactory), NullLoggerFactory.Instance);

        var context = new DefaultHttpContext
        {
            RequestServices = services
        };
        context.Response.Body = new MemoryStream();

        return (new LiteBusExceptionHandler(options, NullLogger<LiteBusExceptionHandler>.Instance), context);
    }

    /// <summary>
    ///     Reads the response body a handler wrote.
    /// </summary>
    /// <param name="context">The HTTP context holding the response body.</param>
    /// <returns>The response body text.</returns>
    private static async Task<string> ReadBodyAsync(DefaultHttpContext context)
    {
        context.Response.Body.Seek(0, SeekOrigin.Begin);
        using var reader = new StreamReader(context.Response.Body);

        return await reader.ReadToEndAsync().ConfigureAwait(false);
    }

    private sealed class StubServiceProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object?> _services = new();

        public void Add(Type type, object? instance)
        {
            _services[type] = instance;
        }

        public object? GetService(Type serviceType)
        {
            return _services.TryGetValue(serviceType, out var service) ? service : null;
        }
    }
}
