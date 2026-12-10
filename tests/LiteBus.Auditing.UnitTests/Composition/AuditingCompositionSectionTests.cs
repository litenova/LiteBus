using System.Collections.Generic;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Capture;
using LiteBus.Auditing.Recording;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Auditing.UnitTests.Composition;

/// <summary>
///     Verifies that the auditing composition section names how audit records are attributed.
/// </summary>
public sealed class AuditingCompositionSectionTests
{
    /// <summary>
    ///     Without a configured resolver, the section names principal attribution.
    /// </summary>
    [Fact]
    public void The_section_names_principal_attribution_without_a_resolver()
    {
        var section = NewSection(new AuditRecordingOptions { Commands = true });

        var data = (IDictionary<string, object?>) section.GetData()!;

        data["actorResolver"].Should().Be("principal");
        data["recordWriter"].Should().Be("built-in");
    }

    /// <summary>
    ///     With a configured resolver type, the section names that resolver and its lifetime.
    /// </summary>
    [Fact]
    public void The_section_names_the_configured_actor_resolver()
    {
        var recording = new AuditRecordingOptions
        {
            Commands = true,
            ActorResolver = typeof(NamedActorResolver),
        };
        var section = NewSection(recording);

        var data = (IDictionary<string, object?>) section.GetData()!;

        data["actorResolver"].Should().Be("NamedActorResolver (Scoped)");
    }

    /// <summary>
    ///     Builds an auditing composition section over the given recording settings.
    /// </summary>
    /// <param name="recording">The record-production settings to snapshot.</param>
    /// <returns>The section.</returns>
    private static AuditingCompositionSection NewSection(AuditRecordingOptions recording)
    {
        var resolution = new AuditCaptureResolution(
            AuditCapture.AfterCommitThroughOutbox(),
            AuditCapture.AfterCommitThroughOutbox(),
            null,
            false);

        return new AuditingCompositionSection(new AuditingOptions(), resolution, null, recording);
    }

    private sealed class NamedActorResolver : IAuditActorResolver
    {
        public AuditActor? Resolve(MessageCompletionContext context)
        {
            return null;
        }
    }
}
