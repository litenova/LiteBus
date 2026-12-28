using System;

namespace LiteBus.Commands.Nesting;

/// <summary>
///     Records the first command commit boundary dispatched within an enclosing non-command mediation scope.
/// </summary>
/// <param name="FirstCommandType">The runtime type of the first command dispatched inside the enclosing scope.</param>
/// <param name="BatchId">
///     The active command batch identifier when the command belonged to a batch, or <see langword="null" /> for a
///     standalone command dispatch.
/// </param>
internal sealed record EnclosingCommandDispatchRecord(Type FirstCommandType, string? BatchId);
