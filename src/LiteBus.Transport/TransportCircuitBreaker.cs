using System;

namespace LiteBus.Transport;

/// <summary>
///     Tracks consecutive transport failures and temporarily rejects new operations when a threshold is exceeded.
/// </summary>
/// <remarks>
///     After the break duration, one caller is admitted as a recovery probe. Other callers remain rejected until that
///     probe records success or failure.
/// </remarks>
public class TransportCircuitBreaker : ITransportCircuitBreaker
{
    private const int ClosedState = 0;

    private const int OpenState = 1;

    private const int HalfOpenState = 2;

    private readonly TransportCircuitBreakerOptions _options;

    private readonly object _stateSync = new();

    private readonly TimeProvider _timeProvider;

    private int _consecutiveFailures;

    private long _generation = 1;

    private long _openedAtTimestamp;

    private int _state;

    /// <summary>
    ///     Creates a circuit breaker from optional settings and a time source.
    /// </summary>
    /// <param name="options">
    ///     Circuit breaker settings. When <see langword="null" />, default settings apply.
    /// </param>
    /// <param name="timeProvider">
    ///     Monotonic time source used to measure break durations. When <see langword="null" />,
    ///     <see cref="TimeProvider.System" /> applies.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     The failure threshold is negative, or the break duration is not positive while the threshold is greater
    ///     than zero.
    /// </exception>
    public TransportCircuitBreaker(
        TransportCircuitBreakerOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        _options = options ?? new TransportCircuitBreakerOptions();
        _timeProvider = timeProvider ?? TimeProvider.System;

        ArgumentOutOfRangeException.ThrowIfNegative(_options.FailureThreshold);

        if (_options.FailureThreshold > 0)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.BreakDuration.Ticks);
        }
    }

    /// <inheritdoc />
    public bool IsOpen
    {
        get
        {
            lock (_stateSync)
            {
                return IsEnabled() && _state != ClosedState;
            }
        }
    }

    /// <inheritdoc />
    public int FailureCount
    {
        get
        {
            lock (_stateSync)
            {
                return _state == ClosedState
                    ? _consecutiveFailures
                    : _options.FailureThreshold;
            }
        }
    }

    /// <inheritdoc />
    public TransportCircuitBreakerPermit AcquirePermit()
    {
        lock (_stateSync)
        {
            if (!IsEnabled() || _state == ClosedState)
            {
                return new TransportCircuitBreakerPermit(_generation, false);
            }

            if (_state == HalfOpenState)
            {
                throw new TransportCircuitBreakerOpenException();
            }

            if (_timeProvider.GetElapsedTime(_openedAtTimestamp) < _options.BreakDuration)
            {
                throw new TransportCircuitBreakerOpenException();
            }

            _state = HalfOpenState;
            return new TransportCircuitBreakerPermit(_generation, true);
        }
    }

    /// <inheritdoc />
    public void RecordSuccess(TransportCircuitBreakerPermit permit)
    {
        lock (_stateSync)
        {
            if (!IsEnabled() || permit.Generation != _generation)
            {
                return;
            }

            if (_state == OpenState || (_state == HalfOpenState && !permit.IsRecoveryProbe))
            {
                return;
            }

            _consecutiveFailures = 0;
            _state = ClosedState;
            _openedAtTimestamp = 0;

            if (permit.IsRecoveryProbe)
            {
                _generation++;
            }
        }
    }

    /// <inheritdoc />
    public void RecordFailure(TransportCircuitBreakerPermit permit)
    {
        lock (_stateSync)
        {
            if (!IsEnabled() || permit.Generation != _generation || _state == OpenState)
            {
                return;
            }

            if (_state == HalfOpenState)
            {
                if (permit.IsRecoveryProbe)
                {
                    OpenCircuit();
                }

                return;
            }

            _consecutiveFailures++;
            TransportCircuitBreakerTelemetry.RecordFailureObserved(_consecutiveFailures);

            if (_consecutiveFailures >= _options.FailureThreshold)
            {
                OpenCircuit();
            }
        }
    }

    /// <inheritdoc />
    public void ReleasePermit(TransportCircuitBreakerPermit permit)
    {
        lock (_stateSync)
        {
            if (!IsEnabled() ||
                permit.Generation != _generation ||
                _state != HalfOpenState ||
                !permit.IsRecoveryProbe)
            {
                return;
            }

            _state = OpenState;
            _generation++;
        }
    }

    private void OpenCircuit()
    {
        _consecutiveFailures = _options.FailureThreshold;
        _openedAtTimestamp = _timeProvider.GetTimestamp();
        _state = OpenState;
        _generation++;
        TransportCircuitBreakerTelemetry.RecordCircuitOpened();
    }

    private bool IsEnabled()
    {
        return _options.FailureThreshold > 0;
    }
}
