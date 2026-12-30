namespace LiteBus.Messaging.Pipeline;

/// <summary>
///     Marks an execution context created by a broadcast mediation strategy so nesting rules can distinguish fan-out
///     event broadcasts with multiple independent subscribers from single-handler enclosing scopes.
/// </summary>
internal sealed class BroadcastExecutionMarker;
