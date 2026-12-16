namespace LiteBus.Analyzers.UnitTests;

/// <summary>
///     Tests for the <see cref="ProcessorEnabledWithoutDispatcherAnalyzer" /> rule.
/// </summary>
public sealed class ProcessorEnabledWithoutDispatcherAnalyzerTests
{
    /// <summary>
    ///     Verifies inbox processor enablement without a dispatcher produces LB1014.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task InboxProcessorWithoutDispatcher_ProducesDiagnostic()
    {
        const string source = """
                              namespace LiteBus.Inbox.Abstractions;

                              public sealed class InboxModuleBuilder
                              {
                                  public InboxModuleBuilder EnableInboxProcessor() => this;
                                  public InboxModuleBuilder RegisterDispatcher(object module) => this;
                              }

                              public static class InboxConfiguration
                              {
                                  public static void Configure(InboxModuleBuilder inbox)
                                      => {|#0:inbox.EnableInboxProcessor()|};
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<ProcessorEnabledWithoutDispatcherAnalyzer>(
            source,
            DiagnosticDescriptors.ProcessorEnabledWithoutDispatcher,
            0,
            "Inbox module configuration",
            "Inbox",
            "UseInProcessDispatch");
    }

    /// <summary>
    ///     Verifies inbox processor enablement with a dispatcher in the same scope produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task InboxProcessorWithDispatcher_ProducesNoDiagnostic()
    {
        const string source = """
                              namespace LiteBus.Inbox.Abstractions;

                              public sealed class InboxModuleBuilder
                              {
                                  public InboxModuleBuilder EnableInboxProcessor() => this;
                                  public InboxModuleBuilder RegisterDispatcher(object module) => this;
                              }

                              public static class InboxConfiguration
                              {
                                  public static void Configure(InboxModuleBuilder inbox)
                                  {
                                      inbox.RegisterDispatcher(new object());
                                      inbox.EnableInboxProcessor();
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<ProcessorEnabledWithoutDispatcherAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies inbox processor enablement with UseInProcessDispatch in the same scope produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task InboxProcessorWithUseInProcessDispatch_ProducesNoDiagnostic()
    {
        const string source = """
                              namespace LiteBus.Inbox.Abstractions;

                              public sealed class InboxModuleBuilder
                              {
                                  public InboxModuleBuilder EnableInboxProcessor() => this;
                                  public InboxModuleBuilder UseInProcessDispatch() => this;
                              }

                              public static class InboxConfiguration
                              {
                                  public static void Configure(InboxModuleBuilder inbox)
                                  {
                                      inbox.UseInProcessDispatch();
                                      inbox.EnableInboxProcessor();
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<ProcessorEnabledWithoutDispatcherAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies outbox processor enablement without a dispatcher produces LB1014.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task OutboxProcessorWithoutDispatcher_ProducesDiagnostic()
    {
        const string source = """
                              namespace LiteBus.Outbox.Abstractions;

                              public sealed class OutboxModuleBuilder
                              {
                                  public OutboxModuleBuilder EnableOutboxProcessor() => this;
                                  public OutboxModuleBuilder RegisterDispatcher(object module) => this;
                              }

                              public static class OutboxConfiguration
                              {
                                  public static void Configure(OutboxModuleBuilder outbox)
                                      => {|#0:outbox.EnableOutboxProcessor()|};
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<ProcessorEnabledWithoutDispatcherAnalyzer>(
            source,
            DiagnosticDescriptors.ProcessorEnabledWithoutDispatcher,
            0,
            "Outbox module configuration",
            "Outbox",
            "UseInProcessDispatch");
    }

    /// <summary>
    ///     Verifies outbox processor enablement with UseInProcessDispatch in the same scope produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task OutboxProcessorWithUseInProcessDispatch_ProducesNoDiagnostic()
    {
        const string source = """
                              namespace LiteBus.Outbox.Abstractions;

                              public sealed class OutboxModuleBuilder
                              {
                                  public OutboxModuleBuilder EnableOutboxProcessor() => this;
                                  public OutboxModuleBuilder UseInProcessDispatch() => this;
                              }

                              public static class OutboxConfiguration
                              {
                                  public static void Configure(OutboxModuleBuilder outbox)
                                  {
                                      outbox.UseInProcessDispatch();
                                      outbox.EnableOutboxProcessor();
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<ProcessorEnabledWithoutDispatcherAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that an invocation whose name is not a processor enablement name produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task UnrelatedInvocation_ProducesNoDiagnostic()
    {
        const string source = """
                              namespace LiteBus.Inbox.Abstractions;

                              public sealed class InboxModuleBuilder
                              {
                                  public InboxModuleBuilder EnableInboxProcessor() => this;
                                  public InboxModuleBuilder RegisterDispatcher(object module) => this;
                              }

                              public static class InboxConfiguration
                              {
                                  public static void Configure(InboxModuleBuilder inbox)
                                      => inbox.RegisterDispatcher(new object());
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<ProcessorEnabledWithoutDispatcherAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a processor enablement name on an unrelated type produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task EnableInboxProcessorOnUnrelatedType_ProducesNoDiagnostic()
    {
        const string source = """
                              namespace LiteBus.Inbox.Abstractions;

                              public sealed class InboxModuleBuilder
                              {
                                  public InboxModuleBuilder EnableInboxProcessor() => this;
                              }

                              public sealed class UnrelatedBuilder
                              {
                                  public UnrelatedBuilder EnableInboxProcessor() => this;
                              }

                              public static class InboxConfiguration
                              {
                                  public static void Configure(UnrelatedBuilder builder)
                                      => builder.EnableInboxProcessor();
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<ProcessorEnabledWithoutDispatcherAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies that a parenthesized processor enablement invocation without a dispatcher produces LB1014.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task ParenthesizedInboxProcessorWithoutDispatcher_ProducesDiagnostic()
    {
        const string source = """
                              namespace LiteBus.Inbox.Abstractions;

                              public sealed class InboxModuleBuilder
                              {
                                  public InboxModuleBuilder EnableInboxProcessor() => this;
                                  public InboxModuleBuilder RegisterDispatcher(object module) => this;
                              }

                              public static class InboxConfiguration
                              {
                                  public static InboxModuleBuilder Configure(InboxModuleBuilder inbox)
                                      => {|#0:(inbox).EnableInboxProcessor()|};
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<ProcessorEnabledWithoutDispatcherAnalyzer>(
            source,
            DiagnosticDescriptors.ProcessorEnabledWithoutDispatcher,
            0,
            "Inbox module configuration",
            "Inbox",
            "UseInProcessDispatch");
    }

    /// <summary>
    ///     Verifies that a generic processor enablement invocation without a dispatcher produces LB1014.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task GenericInboxProcessorWithoutDispatcher_ProducesDiagnostic()
    {
        const string source = """
                              namespace LiteBus.Inbox.Abstractions;

                              public sealed class InboxModuleBuilder
                              {
                                  public InboxModuleBuilder EnableInboxProcessor<TMarker>() => this;
                                  public InboxModuleBuilder RegisterDispatcher(object module) => this;
                              }

                              public static class InboxConfiguration
                              {
                                  public static void Configure(InboxModuleBuilder inbox)
                                      => {|#0:inbox.EnableInboxProcessor<object>()|};
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<ProcessorEnabledWithoutDispatcherAnalyzer>(
            source,
            DiagnosticDescriptors.ProcessorEnabledWithoutDispatcher,
            0,
            "Inbox module configuration",
            "Inbox",
            "UseInProcessDispatch");
    }

    /// <summary>
    ///     Verifies inbox processor enablement with a dispatcher registered by an extension method produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task InboxProcessorWithExtensionDispatcher_ProducesNoDiagnostic()
    {
        const string source = """
                              namespace LiteBus.Inbox.Abstractions;

                              public sealed class InboxModuleBuilder
                              {
                                  public InboxModuleBuilder EnableInboxProcessor() => this;
                              }

                              public static class InboxDispatchExtensions
                              {
                                  public static InboxModuleBuilder UseInProcessDispatch(this InboxModuleBuilder inbox) => inbox;
                              }

                              public static class InboxConfiguration
                              {
                                  public static void Configure(InboxModuleBuilder inbox)
                                  {
                                      inbox.UseInProcessDispatch();
                                      inbox.EnableInboxProcessor();
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<ProcessorEnabledWithoutDispatcherAnalyzer>(source);
    }

    /// <summary>
    ///     Verifies inbox processor enablement with only an outbox dispatcher in scope still produces LB1014.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task InboxProcessorWithOutboxOnlyDispatcher_ProducesDiagnostic()
    {
        const string source = """
                              namespace LiteBus.Inbox.Abstractions
                              {
                                  public sealed class InboxModuleBuilder
                                  {
                                      public InboxModuleBuilder EnableInboxProcessor() => this;
                                      public InboxModuleBuilder UseInProcessDispatch() => this;
                                  }
                              }

                              namespace LiteBus.Outbox.Abstractions
                              {
                                  public sealed class OutboxModuleBuilder
                                  {
                                      public OutboxModuleBuilder EnableOutboxProcessor() => this;
                                      public OutboxModuleBuilder UseInProcessDispatch() => this;
                                  }
                              }

                              public static class ModuleConfiguration
                              {
                                  public static void Configure(
                                      LiteBus.Inbox.Abstractions.InboxModuleBuilder inbox,
                                      LiteBus.Outbox.Abstractions.OutboxModuleBuilder outbox)
                                  {
                                      outbox.UseInProcessDispatch();
                                      {|#0:inbox.EnableInboxProcessor()|};
                                  }
                              }
                              """;

        return AnalyzerTest.VerifyDiagnosticAsync<ProcessorEnabledWithoutDispatcherAnalyzer>(
            source,
            DiagnosticDescriptors.ProcessorEnabledWithoutDispatcher,
            0,
            "Inbox module configuration",
            "Inbox",
            "UseInProcessDispatch");
    }

    /// <summary>
    ///     Verifies that a processor enablement name on a builder in the global namespace produces no diagnostic.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public Task EnableInboxProcessorOnGlobalNamespaceBuilder_ProducesNoDiagnostic()
    {
        const string source = """
                              public sealed class InboxModuleBuilder
                              {
                                  public InboxModuleBuilder EnableInboxProcessor() => this;
                              }

                              public static class InboxConfiguration
                              {
                                  public static void Configure(InboxModuleBuilder builder)
                                      => builder.EnableInboxProcessor();
                              }
                              """;

        return AnalyzerTest.VerifyNoDiagnosticsAsync<ProcessorEnabledWithoutDispatcherAnalyzer>(source);
    }
}
