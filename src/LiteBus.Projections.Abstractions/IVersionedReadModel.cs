namespace LiteBus.Projections.Abstractions;

/// <summary>
///     Implemented by read models that track a monotonic source version for out-of-order <see cref="ProjectionWrite{TReadModel, TKey}.UpsertIfNewer" /> guards.
/// </summary>
public interface IVersionedReadModel
{
    /// <summary>
    ///     Gets the monotonic source version last applied to this read model.
    /// </summary>
    long SourceVersion { get; }
}
