using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Sample.ImmediateDispatch;

/// <summary>
///     Reports an immediate order command whose contents cannot be placed.
/// </summary>
/// <remarks>
///     A malformed order is reported as <see cref="MediationOutcome.Invalid" /> rather than thrown, so the
///     immediate order endpoint can return the invalid result instead of a fault for a non-positive amount.
/// </remarks>
public sealed class PlaceImmediateOrderCommandValidator : ICommandValidator<PlaceImmediateOrderCommand>
{
    /// <inheritdoc />
    public Task<Validity> ValidateAsync(PlaceImmediateOrderCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        List<ValidationFailure> failures = [];

        if (command.Amount <= 0)
        {
            failures.Add(new ValidationFailure(
                "the order amount must be greater than zero",
                nameof(command.Amount),
                "AMOUNT_NOT_POSITIVE"));
        }

        if (command.OrderId == Guid.Empty)
        {
            failures.Add(new ValidationFailure(
                "the order identifier must be supplied",
                nameof(command.OrderId),
                "ORDER_ID_MISSING"));
        }

        return Task.FromResult(failures.Count == 0 ? Validity.Valid : Validity.Invalid(failures));
    }
}
