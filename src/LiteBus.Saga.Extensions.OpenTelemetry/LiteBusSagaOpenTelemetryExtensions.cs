using System;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

using LiteBus.Saga;

namespace LiteBus.Saga.Extensions.OpenTelemetry;

/// <summary>
///     Registers the LiteBus saga activity source and meter with OpenTelemetry providers.
/// </summary>
public static class LiteBusSagaOpenTelemetryExtensions
{
    /// <summary>
    ///     Adds the LiteBus saga activity source to the tracer provider builder.
    /// </summary>
    /// <param name="builder">The tracer provider builder receiving LiteBus saga instrumentation.</param>
    /// <returns>The tracer provider builder for method chaining.</returns>
    public static TracerProviderBuilder AddLiteBusSagaInstrumentation(this TracerProviderBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.AddSource(LiteBusSagaTelemetry.ActivitySourceName);
    }

    /// <summary>
    ///     Adds the LiteBus saga meter to the meter provider builder.
    /// </summary>
    /// <param name="builder">The meter provider builder receiving LiteBus saga metrics.</param>
    /// <returns>The meter provider builder for method chaining.</returns>
    public static MeterProviderBuilder AddLiteBusSagaMetrics(this MeterProviderBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.AddMeter(LiteBusSagaTelemetry.MeterName);
    }
}
