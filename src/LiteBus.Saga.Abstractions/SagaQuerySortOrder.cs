namespace LiteBus.Saga.Abstractions;

/// <summary>
///     Names the row order a saga query returns its matching instances in.
/// </summary>
public enum SagaQuerySortOrder
{
    /// <summary>
    ///     The most recently updated instance comes first. This is the default order.
    /// </summary>
    NewestFirst = 0,

    /// <summary>
    ///     The least recently updated instance comes first, so a bounded scan reads the oldest rows before newer
    ///     ones.
    /// </summary>
    OldestFirst = 1,
}
