using System;
using System.Collections.Generic;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Inbox.Abstractions;

/// <summary>
///     Configures the inbox module and collects its sub-modules.
///     Extension methods for specific backends call
///     <see cref="RegisterStorage" />, <see cref="RegisterDispatcher" />,
///     or <see cref="RegisterIngress" /> on this builder.
/// </summary>
/// <example>
///     Configure inbox processing for orders:
///     <code>
///         builder.EnableInboxProcessor().UseProcessorOptions(new InboxProcessorOptions { BatchSize = 50 });
///         builder.Contracts.Register&lt;OrderPlaced&gt;("orders.placed", 1);
///     </code>
/// </example>
public sealed class InboxModuleBuilder
{
    private readonly MessageContractBuilder _contracts = new();

    private readonly List<DiagnosticCheckRegistration> _diagnosticChecks = [];

    private IInboxIngressModule? _ingressModule;

    private readonly List<IModule> _featureBridgeModules = [];

    private IInboxDispatcherModule? _dispatcherModule;

    private InboxProcessorOptions _processorOptions = new();

    private bool _enableCleanup;

    private bool _enableInboxProcessor;

    private IPayloadEncryptor? _payloadEncryptor;

    private IMessageContractResolver? _contractResolver;

    private bool _useAmbientTrace;

    private bool _useAmbientTenant;

    private IInboxStorageModule? _storageModule;

    /// <summary>
    ///     Gets the deferred contract writer. Registrations are applied to the shared
    ///     <see cref="IMessageContractRegistry" /> when the module builds.
    /// </summary>
    /// <value>
    ///     A deferred contract writer. Registrations apply to the shared registry when the module builds.
    /// </value>
    public IContractWriter Contracts => _contracts;

    /// <summary>
    ///     Gets the options controlling processor batch size, lease duration, and retry.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="InboxProcessorOptions" /> instance. Hook failure policy reads as
    ///     <see cref="ProcessorHookFailurePolicy.DeadLetter" /> when the configured options leave it unset.
    /// </value>
    public InboxProcessorOptions ProcessorOptions => _processorOptions.HookFailurePolicy.HasValue
        ? _processorOptions
        : _processorOptions with
        {
            HookFailurePolicy = ProcessorHookFailurePolicy.DeadLetter
        };

    /// <summary>
    ///     Gets the options controlling the background service lifecycle and poll behavior.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="InboxProcessorHostOptions" /> instance.
    /// </value>
    public InboxProcessorHostOptions ProcessorHostOptions { get; } = new();

    /// <summary>
    ///     Gets the options for the optional inbox retention cleanup loop.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="InboxCleanupHostOptions" /> instance.
    /// </value>
    public InboxCleanupHostOptions CleanupHostOptions { get; } = new();

    /// <summary>
    ///     Gets a value indicating whether the inbox processor background service is registered.
    /// </summary>
    /// <value>
    ///     <see langword="false" /> until <see cref="EnableInboxProcessor" /> is called.
    /// </value>
    public bool IsInboxProcessorEnabled => _enableInboxProcessor;

    /// <summary>
    ///     Gets a value indicating whether the inbox cleanup background service is registered.
    /// </summary>
    /// <value>
    ///     <see langword="false" /> until <see cref="EnableCleanup" /> is called.
    /// </value>
    public bool IsCleanupEnabled => _enableCleanup;

    /// <summary>
    ///     Gets a value indicating whether a storage sub-module was registered on this builder.
    /// </summary>
    /// <value>
    ///     <see langword="false" /> until <see cref="RegisterStorage" /> registers a storage module.
    /// </value>
    public bool IsStorageConfigured => _storageModule is not null;

    /// <summary>
    ///     Gets a value indicating whether a dispatcher sub-module was registered on this builder.
    /// </summary>
    /// <value>
    ///     <see langword="false" /> until <see cref="RegisterDispatcher" /> registers a dispatcher module.
    /// </value>
    public bool IsDispatcherConfigured => _dispatcherModule is not null;

    /// <summary>
    ///     Gets a value indicating whether payload encryption was configured on this builder.
    /// </summary>
    /// <value>
    ///     <see langword="false" /> until <see cref="UsePayloadEncryption" /> registers an encryptor.
    /// </value>
    public bool IsPayloadEncryptionConfigured => _payloadEncryptor is not null;

    /// <summary>
    ///     Gets a value indicating whether untraced accepts inherit the ambient trace.
    /// </summary>
    /// <value>
    ///     <see langword="false" /> until <see cref="UseAmbientTrace" /> is called.
    /// </value>
    public bool IsAmbientTraceEnabled => _useAmbientTrace;

    /// <summary>
    ///     Gets a value indicating whether unscoped accepts inherit the ambient tenant.
    /// </summary>
    /// <value>
    ///     <see langword="false" /> until <see cref="UseAmbientTenant" /> is called.
    /// </value>
    public bool IsAmbientTenantEnabled => _useAmbientTenant;

    /// <summary>
    ///     Activates the background processor that polls for and dispatches
    ///     pending inbox messages.
    /// </summary>
    /// <param name="configure">An optional callback that configures poll interval, startup delay, and adaptive polling.</param>
    /// <returns>The current builder.</returns>
    public InboxModuleBuilder EnableInboxProcessor(Action<InboxProcessorHostOptions>? configure = null)
    {
        _enableInboxProcessor = true;
        configure?.Invoke(ProcessorHostOptions);
        return this;
    }

    /// <summary>
    ///     Registers the inbox retention cleanup background loop for the generic host.
    /// </summary>
    /// <param name="configure">An optional callback that configures cleanup interval and retention.</param>
    /// <returns>The current builder.</returns>
    public InboxModuleBuilder EnableCleanup(Action<InboxCleanupHostOptions>? configure = null)
    {
        _enableCleanup = true;
        configure?.Invoke(CleanupHostOptions);
        return this;
    }

    /// <summary>
    ///     Replaces the default processor options.
    /// </summary>
    /// <param name="options">The batch, lease, owner, and retry options used by the processor.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public InboxModuleBuilder UseProcessorOptions(InboxProcessorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _processorOptions = options;
        return this;
    }

    /// <summary>
    ///     Registers the storage sub-module. Exactly one storage module must be
    ///     registered. Called by extension methods such as UsePostgreSqlStorage().
    /// </summary>
    /// <param name="storageModule">The storage module to register as a child of the inbox module.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="storageModule" /> is <see langword="null" />.</exception>
    /// <exception cref="DurableStorageConfigurationException">Storage was already registered on this builder.</exception>
    public InboxModuleBuilder RegisterStorage(IInboxStorageModule storageModule)
    {
        ArgumentNullException.ThrowIfNull(storageModule);

        if (_storageModule is not null)
        {
            throw new DurableStorageConfigurationException(
                "Inbox storage is already configured. " +
                "Call only one of UsePostgreSqlStorage, UseEntityFrameworkCoreStorage, " +
                "or UseInMemoryStorage.");
        }

        _storageModule = storageModule;
        return this;
    }

    /// <summary>
    ///     Registers the dispatcher sub-module. Exactly one dispatcher must be
    ///     registered. Called by extension methods such as UseInProcessDispatch().
    /// </summary>
    /// <param name="dispatcherModule">The dispatcher module to register as a child of the inbox module.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dispatcherModule" /> is <see langword="null" />.</exception>
    /// <exception cref="DurableStorageConfigurationException">A dispatcher was already registered on this builder.</exception>
    public InboxModuleBuilder RegisterDispatcher(IInboxDispatcherModule dispatcherModule)
    {
        ArgumentNullException.ThrowIfNull(dispatcherModule);

        if (_dispatcherModule is not null)
        {
            throw new DurableStorageConfigurationException(
                "Inbox dispatcher is already configured. " +
                "Call only one inbox dispatcher registration method such as UseInProcessDispatch or a broker-specific Use*Dispatch extension.");
        }

        _dispatcherModule = dispatcherModule;
        return this;
    }

    /// <summary>
    ///     Registers the ingress sub-module. Exactly one ingress source may be registered for an inbox module because
    ///     ingress host options, transport consumer, and background-service ownership are singular per module.
    ///     Called by extension methods such as UseAmqpIngress().
    /// </summary>
    /// <param name="ingressModule">The ingress module to register as a child of the inbox module.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="ingressModule" /> is <see langword="null" />.</exception>
    /// <exception cref="DurableStorageConfigurationException">Ingress was already registered on this builder.</exception>
    public InboxModuleBuilder RegisterIngress(IInboxIngressModule ingressModule)
    {
        ArgumentNullException.ThrowIfNull(ingressModule);

        if (_ingressModule is not null)
        {
            throw new DurableStorageConfigurationException(
                "Inbox ingress is already configured. Register one ingress source per inbox module.");
        }

        _ingressModule = ingressModule;
        return this;
    }

    /// <summary>
    ///     Registers a saga sub-module. Called by extension methods such as <c>EnableSaga()</c>.
    /// </summary>
    /// <param name="sagaModule">The saga module to register as a child of the inbox module.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sagaModule" /> is <see langword="null" />.</exception>
    public InboxModuleBuilder RegisterSaga(IModule sagaModule)
    {
        ArgumentNullException.ThrowIfNull(sagaModule);
        _featureBridgeModules.Add(sagaModule);
        return this;
    }

    /// <summary>
    ///     Registers payload encryption for inbox acceptance and dispatch.
    /// </summary>
    /// <param name="encryptor">The encryptor used before store writes and after store reads.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="encryptor" /> is <see langword="null" />.</exception>
    public InboxModuleBuilder UsePayloadEncryption(IPayloadEncryptor encryptor)
    {
        ArgumentNullException.ThrowIfNull(encryptor);
        _payloadEncryptor = encryptor;
        return this;
    }

    /// <summary>
    ///     Registers the contract resolver used to select the CLR type for contract lookup during acceptance.
    /// </summary>
    /// <param name="resolver">The resolver that overrides contract lookup type selection.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="resolver" /> is <see langword="null" />.</exception>
    public InboxModuleBuilder UseContractResolver(IMessageContractResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _contractResolver = resolver;
        return this;
    }

    /// <summary>
    ///     Collects the contract resolver registered on this builder, if any.
    /// </summary>
    /// <returns>The registered resolver, or <see langword="null" /> when none was registered.</returns>
    internal IMessageContractResolver? CollectContractResolver()
    {
        return _contractResolver;
    }

    /// <summary>
    ///     Collects the configured payload encryptor, if any.
    /// </summary>
    /// <returns>The encryptor registered on this builder.</returns>
    internal IPayloadEncryptor? CollectPayloadEncryptor()
    {
        return _payloadEncryptor;
    }

    /// <summary>
    ///     Propagates ambient trace metadata onto accepted envelopes that carry no explicit trace.
    /// </summary>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     When enabled and an accepted item carries <see cref="MessageTrace.None" />, the envelope factory stamps
    ///     <see cref="MessageTrace.FromAmbient" /> instead. An explicit trace always wins, and outside a mediation
    ///     the factory result is <see cref="MessageTrace.None" /> as before.
    /// </remarks>
    public InboxModuleBuilder UseAmbientTrace()
    {
        _useAmbientTrace = true;
        return this;
    }

    /// <summary>
    ///     Propagates ambient tenant metadata onto accepted envelopes that carry no explicit tenant.
    /// </summary>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     When enabled and an accepted item carries <see cref="TenantScope.Unscoped" />, the envelope factory stamps
    ///     the tenant of the ambient execution identity instead. An explicit <see cref="TenantScope.Isolated" /> always
    ///     wins, and outside a mediation the factory result stays unscoped as before.
    /// </remarks>
    public InboxModuleBuilder UseAmbientTenant()
    {
        _useAmbientTenant = true;
        return this;
    }

    /// <summary>
    ///     Collects the envelope options for factory registration, if any.
    /// </summary>
    /// <returns>The envelope options registered on this builder.</returns>
    internal InboxEnvelopeOptions? CollectEnvelopeOptions()
    {
        return _useAmbientTrace || _useAmbientTenant
            ? new InboxEnvelopeOptions { UseAmbientTrace = _useAmbientTrace, UseAmbientTenant = _useAmbientTenant }
            : null;
    }

    /// <summary>
    ///     Registers a consumer-owned diagnostic probe for this inbox.
    /// </summary>
    /// <typeparam name="TCheck">The probe type that implements <see cref="IDiagnosticCheck" />.</typeparam>
    /// <param name="name">The probe name reported to operators and health hosts.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException"><paramref name="name" /> is blank.</exception>
    public InboxModuleBuilder AddDiagnosticCheck<TCheck>(string name)
        where TCheck : IDiagnosticCheck
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _diagnosticChecks.Add(new DiagnosticCheckRegistration(typeof(TCheck), name));
        return this;
    }

    /// <summary>
    ///     Collects consumer-owned diagnostic probes registered on this builder.
    /// </summary>
    /// <returns>The diagnostic probe registrations declared on this builder.</returns>
    internal IReadOnlyList<DiagnosticCheckRegistration> CollectDiagnosticChecks()
    {
        return _diagnosticChecks;
    }

    /// <summary>
    ///     Collects configured sub-modules in storage, dispatcher, then ingress order.
    /// </summary>
    /// <returns>The sub-modules declared on this builder.</returns>
    public IReadOnlyList<IModule> CollectSubModules()
    {
        List<IModule> modules = [];

        if (_storageModule is not null)
        {
            modules.Add(_storageModule);
        }

        if (_dispatcherModule is not null)
        {
            modules.Add(_dispatcherModule);
        }

        if (_ingressModule is not null)
        {
            modules.Add(_ingressModule);
        }
        modules.AddRange(_featureBridgeModules);
        return modules;
    }

    /// <summary>
    ///     Applies deferred contract registrations to the live registry.
    /// </summary>
    /// <param name="registry">The shared message contract registry.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registry" /> is <see langword="null" />.</exception>
    public void ApplyContracts(IMessageContractRegistry registry)
    {
        _contracts.ApplyTo(registry);
    }
}
