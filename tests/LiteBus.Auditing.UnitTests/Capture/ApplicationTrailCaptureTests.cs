using LiteBus.Auditing.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Auditing.UnitTests.Capture;

/// <summary>
///     Verifies that composition rejects a capture mode configured beside an application trail, where the mode
///     would otherwise be silently ignored.
/// </summary>
public sealed class ApplicationTrailCaptureTests
{
    [Fact]
    public void BeforeAndOutcome_with_an_application_trail_instance_is_rejected()
    {
        var configuration = new CaptureFakeModuleConfiguration();
        var trail = new RecordingAuditTrail();

        var act = () => new AuditingModule(auditing => auditing
            .ForCommands()
            .Capture(AuditCapture.BeforeAndOutcome())
            .UseTrailInstance(trail)).Build(configuration);

        act.Should().Throw<AuditConfigurationException>()
            .WithMessage("*BeforeAndOutcome*application trail*silently ignored*");
    }

    [Fact]
    public void AfterCommitThroughOutbox_with_an_application_trail_type_is_rejected()
    {
        var configuration = new CaptureFakeModuleConfiguration();

        var act = () => new AuditingModule(auditing => auditing
            .ForCommands()
            .Capture(AuditCapture.AfterCommitThroughOutbox())
            .UseTrail<RecordingAuditTrail>()).Build(configuration);

        act.Should().Throw<AuditConfigurationException>()
            .WithMessage("*AfterCommitThroughOutbox*application trail*");
    }

    [Fact]
    public void An_explicit_WithChange_with_an_application_trail_is_rejected()
    {
        var configuration = new CaptureFakeModuleConfiguration();

        var act = () => new AuditingModule(auditing => auditing
            .ForCommands()
            .Capture(AuditCapture.WithChange())
            .UseTrailInstance(new RecordingAuditTrail())).Build(configuration);

        act.Should().Throw<AuditConfigurationException>()
            .WithMessage("*WithChange(AfterCommit)*application trail*");
    }

    [Fact]
    public void A_capture_set_by_a_second_configuration_call_with_an_application_trail_is_rejected()
    {
        var configuration = new CaptureFakeModuleConfiguration();
        var module = new AuditingModule(auditing => auditing
            .ForCommands()
            .UseTrailInstance(new RecordingAuditTrail()));

        module.Configure(auditing => auditing.Capture(AuditCapture.BeforeAndOutcome()), _ => { });

        var act = () => module.Build(configuration);

        act.Should().Throw<AuditConfigurationException>().WithMessage("*BeforeAndOutcome*");
    }

    [Fact]
    public void An_application_trail_without_a_capture_builds()
    {
        var configuration = new CaptureFakeModuleConfiguration();
        var trail = new RecordingAuditTrail();

        new AuditingModule(auditing => auditing
            .ForCommands()
            .UseTrailInstance(trail)).Build(configuration);

        var descriptor = configuration.DependencyRegistry
            .Single(candidate => candidate.DependencyType == typeof(IAuditTrail));

        descriptor.Instance.Should().BeSameAs(trail);
    }

    [Fact]
    public void The_capture_rejection_is_a_composition_fault()
    {
        var configuration = new CaptureFakeModuleConfiguration();

        var act = () => new AuditingModule(auditing => auditing
            .ForCommands()
            .Capture(AuditCapture.BeforeAndOutcome())
            .UseTrailInstance(new RecordingAuditTrail())).Build(configuration);

        act.Should().Throw<LiteBusConfigurationException>();
    }
}
