using System.Collections.Generic;

namespace LiteBus.Outbox.Abstractions;

/// <summary>
///     Carries one page of outbox envelopes with the cursor for the next page.
/// </summary>
/// <param name="Items">The envelopes in this page.</param>
/// <param name="HasMore">Whether another page exists after this one.</param>
/// <param name="NextCursor">
///     The cursor to pass on the next request when <paramref name="HasMore" /> is
///     <see langword="true" />.
/// </param>
public sealed record OutboxMessagePage(
    IReadOnlyList<OutboxEnvelope> Items,
    bool HasMore,
    string? NextCursor);
