namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Settings applied to every command in one batch.
/// </summary>
public sealed class CommandBatchSettings
{
    /// <summary>
    ///     Gets the mediation settings applied to every command in the batch.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="CommandMediationSettings" /> instance.
    /// </value>
    /// <remarks>
    ///     Each command receives its own copy of <see cref="CommandMediationSettings.Items" />, so one command's
    ///     pipeline never sees the items another command's pipeline wrote.
    /// </remarks>
    public CommandMediationSettings Mediation { get; init; } = new();
}
