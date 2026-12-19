using System;
using System.Collections.Generic;
using LiteBus.Commands.Abstractions;

#pragma warning disable CA1000 // Static factories on generic batch records preserve typed writer ergonomics.

namespace LiteBus.Commands.Recurring;

/// <summary>
///     The commands of one type one pass of a recurring batch loop sends.
/// </summary>
/// <typeparam name="TCommand">The command type the batch carries.</typeparam>
/// <remarks>
///     <para>
///         The typed counterpart of <see cref="RecurringCommandBatch" />. A typed batch source returns it directly, so
///         its commands need no manual cast to <see cref="ICommand" />. It converts to <see cref="RecurringCommandBatch" />
///         through an implicit conversion, which is what the loop consumes.
///     </para>
/// </remarks>
public sealed record RecurringCommandBatch<TCommand> : IRecurringWorkReport
    where TCommand : ICommand
{
    /// <summary>
    ///     Gets an empty batch, which sends nothing and waits the interval.
    /// </summary>
    public static RecurringCommandBatch<TCommand> Empty { get; } = new() { Items = [] };

    /// <summary>
    ///     Gets the items the pass sends, in list order.
    /// </summary>
    public required IReadOnlyList<TCommand> Items { get; init; }

    /// <summary>
    ///     Gets how the pass sends <see cref="Items" />: as one atomic batch, or one mediation per item.
    /// </summary>
    /// <value>
    ///     <see cref="RecurringBatchIsolation.Atomic" /> unless the batch was built with
    ///     <see cref="RecurringBatchIsolation.PerItem" />.
    /// </value>
    public RecurringBatchIsolation Isolation { get; init; } = RecurringBatchIsolation.Atomic;

    /// <inheritdoc />
    public bool HasMoreWork { get; init; }

    /// <summary>
    ///     Creates an atomic batch from the given commands, each sent without an identity.
    /// </summary>
    /// <param name="commands">The commands the pass sends, in list order.</param>
    /// <param name="hasMoreWork">
    ///     <see langword="true" /> when the source filled its read and more is waiting, so the loop starts the next
    ///     pass without waiting.
    /// </param>
    /// <returns>The batch the pass sends as one atomic batch.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="commands" /> is <see langword="null" />.</exception>
    public static RecurringCommandBatch<TCommand> From(IReadOnlyList<TCommand> commands, bool hasMoreWork = false)
    {
        ArgumentNullException.ThrowIfNull(commands);

        return new RecurringCommandBatch<TCommand> { Items = commands, HasMoreWork = hasMoreWork };
    }

    /// <summary>
    ///     Creates a batch from the given commands.
    /// </summary>
    /// <param name="commands">The commands the pass sends, in list order.</param>
    /// <param name="hasMoreWork">
    ///     <see langword="true" /> when the source filled its read and more is waiting, so the loop starts the next
    ///     pass without waiting.
    /// </param>
    /// <param name="isolation">
    ///     How the pass sends <paramref name="commands" />: as one atomic batch, or one mediation per item.
    /// </param>
    /// <returns>The batch the pass sends.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="commands" /> is <see langword="null" />.</exception>
    public static RecurringCommandBatch<TCommand> From(
        IReadOnlyList<TCommand> commands,
        bool hasMoreWork,
        RecurringBatchIsolation isolation)
    {
        ArgumentNullException.ThrowIfNull(commands);

        return new RecurringCommandBatch<TCommand>
        {
            Items = commands,
            HasMoreWork = hasMoreWork,
            Isolation = isolation,
        };
    }

    /// <summary>
    ///     Converts this typed batch to the non-generic batch the recurring loop consumes.
    /// </summary>
    /// <param name="typed">The typed batch to convert.</param>
    /// <returns>The non-generic batch carrying the same commands, isolation, and work report.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="typed" /> is <see langword="null" />.</exception>
    public static implicit operator RecurringCommandBatch(RecurringCommandBatch<TCommand> typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(typed.Items);

        var items = new RecurringCommandItem[typed.Items.Count];

        for (var index = 0; index < typed.Items.Count; index++)
        {
            items[index] = new RecurringCommandItem(typed.Items[index]);
        }

        return new RecurringCommandBatch
        {
            Items = items,
            HasMoreWork = typed.HasMoreWork,
            Isolation = typed.Isolation,
        };
    }
}
#pragma warning restore CA1000
