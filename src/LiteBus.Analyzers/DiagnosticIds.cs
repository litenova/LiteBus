namespace LiteBus.Analyzers;

/// <summary>
///     Diagnostic rule identifiers emitted by LiteBus analyzers.
/// </summary>
internal static class DiagnosticIds
{
    internal const string DuplicateCommandHandler = "LB1001";

    internal const string QueryHandlerImpurity = "LB1003";

    internal const string CommandWithResultScheduledToInbox = "LB1004";

    internal const string UnsupportedOpenGenericHandler = "LB1005";

    internal const string MissingMessageContractRegistration = "LB1007";

    internal const string MissingCommandHandler = "LB1008";

    internal const string MissingQueryHandler = "LB1009";

    internal const string DuplicateQueryHandler = "LB1010";

    internal const string OrphanHandlerTag = "LB1011";

    internal const string DuplicateHandlerAcrossAssemblies = "LB1012";

    internal const string TransactionalOutboxWithoutDbContext = "LB1013";

    internal const string ProcessorEnabledWithoutDispatcher = "LB1014";

    internal const string TransactionalStorageWithoutInterceptor = "LB1015";

    internal const string TransactionalInboxWithoutDbContext = "LB1016";

    internal const string ExplicitMessageContractRegistration = "LB1017";

    internal const string MissingAuditDeclaration = "LB1018";

    internal const string UntypedShortcutOnResultMessage = "LB1019";

    internal const string MissingDeclaration = "LB1020";

    internal const string UnresolvedRequiredDeclaration = "LB1021";

    internal const string ReservedHandlerPriority = "LB1022";

    internal const string NestedMediationInCommandHandler = "LB1023";

    internal const string ExternalSideEffectInCommandHandler = "LB1024";

    internal const string NonTransactionalOutboxInCommandHandler = "LB1025";

    internal const string TransactionalOutboxContextNotConfigured = "LB1026";

    internal const string SubscriberNameReused = "LB1027";

    internal const string DefinitionMixesConcerns = "LB1028";

    internal const string UnattributedContractInRegisteredAssembly = "LB1029";

    internal const string ContractRegistrationMismatch = "LB1030";

    internal const string UndecidedDomainEvent = "LB1031";

    internal const string MissingIdempotencyReplayResult = "LB1032";

    internal const string MissingContextLoader = "LB1033";

    internal const string DuplicateContextLoader = "LB1034";

    internal const string ServiceLocatorMediatorResolution = "LB1035";

    internal const string MultipleCommandsInMessageHandler = "LB1036";
}
