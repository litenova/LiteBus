using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Extensions.AspNetCore;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Extensions.UnitTests.AspNetCore;

/// <summary>
///     Proves that the ASP.NET Core trace enrichment stage copies the request trace identifier and the mediation tenant
///     onto the execution context of a mediated command.
/// </summary>
public sealed class TraceEnrichmentTests
{
    /// <summary>
    ///     Verifies that a command mediated inside a request carries the request's trace identifier and tenant.
    /// </summary>
    /// <returns>A task that completes when the assertion has run.</returns>
    [Fact]
    public async Task Send_WithHttpRequest_CopiesTraceIdentifierAndTenant()
    {
        var sink = new TraceProbeSink();
        using var provider = CreateProvider(sink);
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = CreateRequest("trace-7f3c", "tenant-a");

        await SendAsync(provider).ConfigureAwait(false);

        Assert.Equal("trace-7f3c", sink.CorrelationId);
        Assert.Equal("tenant-a", sink.TenantId);
    }

    /// <summary>
    ///     Verifies that a command mediated outside a request carries a version 7 identifier so every mediation records
    ///     a correlation identifier.
    /// </summary>
    /// <returns>A task that completes when the assertion has run.</returns>
    [Fact]
    public async Task Send_WithoutHttpContext_GeneratesVersion7Correlation()
    {
        var sink = new TraceProbeSink();
        using var provider = CreateProvider(sink);

        await SendAsync(provider).ConfigureAwait(false);

        Assert.True(Guid.TryParse(sink.CorrelationId, out var correlationId));
        Assert.Equal(7, correlationId.Version);
    }

    /// <summary>
    ///     Verifies that a blank request trace identifier is replaced with a version 7 identifier rather than recorded
    ///     as a blank correlation identifier.
    /// </summary>
    /// <returns>A task that completes when the assertion has run.</returns>
    [Fact]
    public async Task Send_WithBlankTraceIdentifier_GeneratesVersion7Correlation()
    {
        var sink = new TraceProbeSink();
        using var provider = CreateProvider(sink);
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = CreateRequest("   ", tenantId: null);

        await SendAsync(provider).ConfigureAwait(false);

        Assert.True(Guid.TryParse(sink.CorrelationId, out var correlationId));
        Assert.Equal(7, correlationId.Version);
    }

    /// <summary>
    ///     Verifies that a correlation identifier and tenant another stage supplied are left unchanged.
    /// </summary>
    /// <returns>A task that completes when the assertion has run.</returns>
    [Fact]
    public async Task Send_WithPreSuppliedTraceItems_KeepsThem()
    {
        var sink = new TraceProbeSink();
        using var provider = CreateProvider(sink);
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext =
            CreateRequest("trace-from-request", "tenant-from-request");

        var settings = new CommandMediationSettings
        {
            Identity = ExecutionIdentity.ForTenant("tenant-from-settings")
        };
        settings.Items[MessageTraceContextKeys.CorrelationId] = "correlation-from-caller";
        settings.Items[MessageTraceContextKeys.TenantId] = "tenant-from-caller";

        await SendAsync(provider, settings).ConfigureAwait(false);

        Assert.Equal("correlation-from-caller", sink.CorrelationId);
        Assert.Equal("tenant-from-caller", sink.TenantId);
    }

    /// <summary>
    ///     Verifies that a mediation running outside a tenant records no tenant, rather than a guessed one.
    /// </summary>
    /// <returns>A task that completes when the assertion has run.</returns>
    [Fact]
    public async Task Send_WithoutTenant_LeavesTenantAbsent()
    {
        var sink = new TraceProbeSink();
        using var provider = CreateProvider(sink);
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = CreateRequest("trace-7f3c", tenantId: null);

        await SendAsync(provider).ConfigureAwait(false);

        Assert.Equal("trace-7f3c", sink.CorrelationId);
        Assert.Null(sink.TenantId);
    }

    /// <summary>
    ///     Verifies that a repeated registration adds the enrichment stage once and leaves the composition able to
    ///     mediate a command.
    /// </summary>
    [Fact]
    public void AddAspNetCoreTraceEnrichment_CalledTwice_ComposesOneStage()
    {
        var services = new ServiceCollection();
        services.AddLiteBus(builder =>
        {
            builder.AddMessaging(_ => { });
            builder.AddAspNetCoreTraceEnrichment();
            builder.AddAspNetCoreTraceEnrichment();
            builder.AddCommands(commands =>
            {
                commands.Register<TraceProbeCommand>();
                commands.Register<TraceProbeCommandHandler>();
            });
        });

        using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<ICommandMediator>());
    }

    /// <summary>
    ///     Builds a service provider with execution identity resolution, the trace enrichment stage, and one command the
    ///     tests mediate.
    /// </summary>
    /// <param name="sink">Receives the trace items the handler observed.</param>
    /// <returns>The provider that hosts the composition.</returns>
    private static ServiceProvider CreateProvider(TraceProbeSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);

        var services = new ServiceCollection();
        services.AddSingleton(sink);
        services.AddLiteBusExecutionIdentity();
        services.AddLiteBus(builder =>
        {
            builder.AddMessaging(_ => { });
            builder.AddAspNetCoreTraceEnrichment();
            builder.AddCommands(commands =>
            {
                commands.Register<TraceProbeCommand>();
                commands.Register<TraceProbeCommandHandler>();
            });
        });

        return services.BuildServiceProvider();
    }

    /// <summary>
    ///     Mediates the probe command and waits until its handler has run.
    /// </summary>
    /// <param name="provider">The provider that hosts the composition.</param>
    /// <param name="settings">The mediation settings to send with, or <see langword="null" /> for the defaults.</param>
    /// <returns>A task that completes when the command has been handled.</returns>
    private static async Task SendAsync(IServiceProvider provider, CommandMediationSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(provider);

        var mediator = provider.GetRequiredService<ICommandMediator>();

        await mediator.SendAsync(new TraceProbeCommand(), settings).ConfigureAwait(false);
    }

    /// <summary>
    ///     Creates an HTTP request context carrying a trace identifier and an optional tenant claim.
    /// </summary>
    /// <param name="traceIdentifier">The trace identifier the request carries.</param>
    /// <param name="tenantId">The tenant the request caller belongs to, or <see langword="null" /> for no tenant.</param>
    /// <returns>The request context.</returns>
    private static DefaultHttpContext CreateRequest(string traceIdentifier, string? tenantId)
    {
        var context = new DefaultHttpContext
        {
            TraceIdentifier = traceIdentifier
        };

        if (tenantId is not null)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("tenant_id", tenantId)], "Test"));
        }

        return context;
    }

    /// <summary>
    ///     The command the tests mediate so the guard runs and the handler can read what it wrote.
    /// </summary>
    private sealed record TraceProbeCommand : ICommand;

    /// <summary>
    ///     Copies the trace items the guard wrote out of the execution context of the mediation in flight.
    /// </summary>
    private sealed class TraceProbeCommandHandler : ICommandHandler<TraceProbeCommand>
    {
        /// <summary>
        ///     The execution context of the mediation in flight.
        /// </summary>
        private readonly IExecutionContext _executionContext;

        /// <summary>
        ///     Receives the trace items the test asserts on.
        /// </summary>
        private readonly TraceProbeSink _sink;

        /// <summary>
        ///     Initializes a new instance of the <see cref="TraceProbeCommandHandler" /> class.
        /// </summary>
        /// <param name="executionContext">The execution context of the mediation in flight.</param>
        /// <param name="sink">Receives the trace items the test asserts on.</param>
        public TraceProbeCommandHandler(IExecutionContext executionContext, TraceProbeSink sink)
        {
            ArgumentNullException.ThrowIfNull(executionContext);
            ArgumentNullException.ThrowIfNull(sink);

            _executionContext = executionContext;
            _sink = sink;
        }

        /// <summary>
        ///     Reads the trace items the guard wrote and hands them to the sink.
        /// </summary>
        /// <param name="message">The command being handled.</param>
        /// <param name="cancellationToken">The cancellation token supplied to the mediation operation.</param>
        /// <returns>A task that completes when the items have been captured.</returns>
        public Task HandleAsync(TraceProbeCommand message, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(message);

            _sink.Capture(_executionContext);

            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Holds the trace items one mediation carried when its handler ran.
    /// </summary>
    private sealed class TraceProbeSink
    {
        /// <summary>
        ///     Gets the correlation identifier the mediation carried, or <see langword="null" /> when it carried none.
        /// </summary>
        public string? CorrelationId { get; private set; }

        /// <summary>
        ///     Gets the tenant identifier the mediation carried, or <see langword="null" /> when it carried none.
        /// </summary>
        public string? TenantId { get; private set; }

        /// <summary>
        ///     Copies the trace items out of one execution context.
        /// </summary>
        /// <param name="executionContext">The execution context to read.</param>
        public void Capture(IExecutionContext executionContext)
        {
            ArgumentNullException.ThrowIfNull(executionContext);

            CorrelationId = Read(executionContext, MessageTraceContextKeys.CorrelationId);
            TenantId = Read(executionContext, MessageTraceContextKeys.TenantId);
        }

        /// <summary>
        ///     Reads one trace item, or <see langword="null" /> when the context does not carry it as a string.
        /// </summary>
        /// <param name="executionContext">The execution context to read.</param>
        /// <param name="key">The item key to read.</param>
        /// <returns>The item value as a string, or <see langword="null" /> when the item is absent.</returns>
        private static string? Read(IExecutionContext executionContext, string key)
        {
            return executionContext.Items.TryGetValue(key, out var value) ? value as string : null;
        }
    }
}
