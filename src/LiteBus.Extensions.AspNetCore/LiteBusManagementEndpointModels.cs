using System;
using System.Collections.Generic;
using LiteBus.Runtime.Abstractions.Diagnostics;
using ProcessorState = LiteBus.Inbox.Abstractions.ProcessorState;

namespace LiteBus.Extensions.AspNetCore;

/// <summary>
///     JSON payload types for LiteBus management endpoints.
/// </summary>
public static partial class LiteBusManagementEndpointExtensions
{
    /// <summary>
    ///     JSON payload that confirms an unrestricted message purge.
    /// </summary>
    private sealed record PurgeConfirmRequest
    {
        /// <summary>
        ///     Whether the caller confirms deleting all rows matched by the filter.
        /// </summary>
        /// <value>
        ///     Must be <see langword="true" /> when the query string does not narrow the purge filter.
        /// </value>
        public bool Confirm { get; set; }
    }

    /// <summary>
    ///     JSON payload for a selective requeue request.
    /// </summary>
    private sealed record RequeueMessagesRequest
    {
        /// <summary>
        ///     Message identifiers to requeue.
        /// </summary>
        public IReadOnlyList<Guid> MessageIds { get; init; } = [];
    }

    /// <summary>
    ///     JSON payload for inbox processor state responses.
    /// </summary>
    private sealed record ProcessorStateResponse
    {
        /// <summary>
        ///     Reported inbox processor state.
        /// </summary>
        public ProcessorState State { get; init; }
    }

    /// <summary>
    ///     JSON payload for outbox processor state responses.
    /// </summary>
    private sealed record OutboxProcessorStateResponse
    {
        /// <summary>
        ///     Reported outbox processor state.
        /// </summary>
        public Outbox.Abstractions.ProcessorState State { get; init; }
    }

    /// <summary>
    ///     JSON payload for a single diagnostic probe outcome.
    /// </summary>
    private sealed record DiagnosticProbeResponse
    {
        /// <summary>
        ///     Probe name.
        /// </summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>
        ///     Reported status.
        /// </summary>
        public DiagnosticStatus Status { get; init; }

        /// <summary>
        ///     Probe summary text.
        /// </summary>
        public string Description { get; init; } = string.Empty;

        /// <summary>
        ///     Optional structured values from the probe.
        /// </summary>
        public IReadOnlyDictionary<string, object>? Data { get; init; }
    }
}
