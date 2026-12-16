# Idempotency Replay Result

## Header

- **ID**: `analyzers.missing-idempotency-replay-result`
- **Diagnostics**: `LB1032` (Warning)
- **Maturity**: GA
- **Summary**: Reports a keyed idempotency declaration for a result-producing command that omits `ReplayResult = true`. A repeat then has no recorded answer to replay.

## Purpose

`KeyedIdempotencyDeclaration.ReplayResult` defaults to `false`. For a command that produces no result that default is correct, because a repeat needs no answer. For an `ICommand<TResult>` the first attempt stores no payload, so when a duplicate delivery arrives the built-in shortcut cannot answer and raises `PipelineContractException`. Single-call tests pass, because nothing repeats the command. The failure waits for the first duplicate in production.

This rule moves the report to build time, at the declaration that needs the fix. It is one of two checks on the same mistake, at two different points.

| Point | Covers | Severity |
| --- | --- | --- |
| This rule, `LB1032` | A direct keyed declaration in the compilation | Warning, suppressible, absent without the analyzer package |
| Startup validation, when `EnableIdempotency()` is active | Every registered concrete result command whose resolved declaration omits replay, however the declaration was produced | `LiteBusConfigurationException`, always on |

The startup check in `CommandModule` reads the resolved declaration from the message registry, so it also covers declarations built by a default, a convention, a catalog, or a helper in another assembly. It allows a command when a custom typed shortcut runs ahead of `IdempotentCommandShortcut<TCommand, TCommandResult>` in the effective shortcut order, or when the built-in typed shortcut is absent. A custom shortcut registered behind the built-in one does not satisfy startup validation, even though its presence suppresses this analyzer rule. The runtime guard stays as the last line: a custom shortcut ahead of the built-in one that returns `Shortcut.None` still ends in `PipelineContractException` on a repeat rather than an invented default answer. See [Commands That Produce a Result](../../concepts/idempotency.md#commands-that-produce-a-result).

## Trigger Conditions

The rule reports a declaration when every condition below holds:

- The described type implements `ICommand<TResult>` for some result type.
- The declaration is stated through `IIdempotencyDefinition<TCommand>`, `IMessageDefinition<TCommand, IdempotencyDeclaration>`, `IMessageDefinition<TCommand>.Describe`, or an `IMultiMessageDefinition` catalog lambda using `Describe` or `Replace`.
- The analyzed expression directly creates the declaration through `IdempotencyDeclaration.KeyedBy`, `IdempotencyDeclaration.KeyedByContext`, or `new KeyedIdempotencyDeclaration`, including a chain through `WithFingerprint` or `ReleaseClaimWhen` and a trailing `with` expression.
- The expression does not set `ReplayResult = true`. Setting it to `false` reports. A non-constant `ReplayResult` expression is treated as covered, so the rule stays silent rather than guessing.
- No custom typed `IMessageShortcut<TCommand, TResult>` for the command is declared in the compilation or in a referenced assembly. The built-in `IdempotentCommandShortcut<TCommand, TCommandResult>` does not count, and neither does an untyped shortcut.

The rule stays silent for a void `ICommand`, for `IdempotencyDeclaration.Exempt(...)`, for a declaration returned by a delegated helper call, and for an inherited definition that resolves only to void commands. It reports once at compilation end, so an editor analyzing one open file shows nothing inline; the diagnostic appears in the error list after a build.

## Bad Example

```csharp
using System;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;

public sealed record SubmitRefundCommand(Guid RefundId) : ICommand<Guid>;

// LB1032: the first call stores no payload, so a duplicate delivery has no answer to replay
public sealed class SubmitRefundCommandIdempotency : IIdempotencyDefinition<SubmitRefundCommand>
{
    public IdempotencyDeclaration Idempotency =>
        IdempotencyDeclaration.KeyedBy<SubmitRefundCommand>(command => command.RefundId.ToString());
}
```

## Good Example

```csharp
using System;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;

public sealed record SubmitRefundCommand(Guid RefundId) : ICommand<Guid>;

public sealed class SubmitRefundCommandIdempotency : IIdempotencyDefinition<SubmitRefundCommand>
{
    public IdempotencyDeclaration Idempotency =>
        IdempotencyDeclaration.KeyedBy<SubmitRefundCommand>(command => command.RefundId.ToString())
            with { ReplayResult = true };
}
```

The alternative fix is a custom typed shortcut for the command. Register it so it runs ahead of `IdempotentCommandShortcut<TCommand, TCommandResult>`; startup validation checks that order, while this rule only checks that a custom typed shortcut exists. The custom shortcut then owns answering repeats. Returning `Shortcut.None` passes the repeat onward, and with `ReplayResult = false` no payload was stored, so the built-in shortcut raises `PipelineContractException` instead of answering.

## Packages

- `LiteBus.Analyzers`

## Test Coverage

| Test method | Project |
| --- | --- |
| `KeyedDefinitionOnVoidCommand_ProducesNoDiagnostic` | `LiteBus.Analyzers.UnitTests` |
| `KeyedDefinitionWithReplayResultTrueAndChains_ProducesNoDiagnostic` | `LiteBus.Analyzers.UnitTests` |
| `NonConstantReplayResult_ProducesNoDiagnostic` | `LiteBus.Analyzers.UnitTests` |
| `ExemptAndDelegatedHelperCalls_ProduceNoDiagnostic` | `LiteBus.Analyzers.UnitTests` |
| `CustomTypedShortcutInSameCompilation_ProducesNoDiagnostic` | `LiteBus.Analyzers.UnitTests` |
| `CustomTypedShortcutInReferencedAssembly_ProducesNoDiagnostic` | `LiteBus.Analyzers.UnitTests` |
| `KeyedDefinitionWithoutReplayResult_ProducesDiagnostic` | `LiteBus.Analyzers.UnitTests` |
| `ExplicitReplayResultFalse_ProducesDiagnostic` | `LiteBus.Analyzers.UnitTests` |
| `GenericMessageDefinitionWithoutReplayResult_ProducesDiagnostic` | `LiteBus.Analyzers.UnitTests` |
| `DescribeMethodWithoutReplayResult_ProducesDiagnostic` | `LiteBus.Analyzers.UnitTests` |
| `MultiMessageCatalogWithoutReplayResult_ProducesDiagnostic` | `LiteBus.Analyzers.UnitTests` |
| `UntypedShortcutAndBuiltInIdempotentCommandShortcut_StillProduceDiagnostic` | `LiteBus.Analyzers.UnitTests` |
| `InheritedBaseDefinition_ReportsForResultCommandOnly` | `LiteBus.Analyzers.UnitTests` |
| `PerFileAnalysis_ProducesNoDiagnostics` | `LiteBus.Analyzers.UnitTests` |

## References

- [In-Process Idempotency](../../concepts/idempotency.md)
- [Command Idempotency](../../catalog/mediator/command-idempotency.md)
- [Troubleshooting](../../operations/troubleshooting.md)
