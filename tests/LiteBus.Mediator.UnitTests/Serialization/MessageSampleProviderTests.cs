using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Mediator.UnitTests.Serialization;

/// <summary>
///     Covers the ordered sample value providers the default message sample factory consults.
/// </summary>
[Collection("Sequential")]
public sealed class MessageSampleProviderTests : LiteBusTestBase
{
    /// <summary>
    ///     Samples a guarded root through its provider.
    /// </summary>
    [Fact]
    public async Task CreateSample_WithProvider_ShouldSampleGuardedRoot()
    {
        var factory = new DefaultMessageSampleFactory([new GuardedBoxProvider(500)]);

        var sample = await factory.CreateSampleAsync(typeof(GuardedBox)).ConfigureAwait(false);

        sample.Should().BeOfType<GuardedBox>().Which.Code.Should().Be(500);
    }

    /// <summary>
    ///     Samples a nested constructor member through its provider.
    /// </summary>
    [Fact]
    public async Task CreateSample_WithProvider_ShouldSampleNestedConstructorMember()
    {
        var factory = new DefaultMessageSampleFactory([new GuardedBoxProvider(500)]);

        var sample = await factory.CreateSampleAsync(typeof(OrderWithBox)).ConfigureAwait(false);

        sample.Should().BeOfType<OrderWithBox>().Which.Box.Code.Should().Be(500);
    }

    /// <summary>
    ///     Fills a writable property through its provider one level down.
    /// </summary>
    [Fact]
    public async Task CreateSample_WithProvider_ShouldFillWritableProperty()
    {
        var factory = new DefaultMessageSampleFactory([new GuardedBoxProvider(500)]);

        var sample = await factory.CreateSampleAsync(typeof(Shipment)).ConfigureAwait(false);

        sample.Should().BeOfType<Shipment>().Which.Box.Should().NotBeNull();
        sample.Should().BeOfType<Shipment>().Which.Box!.Code.Should().Be(500);
    }

    /// <summary>
    ///     Samples a collection element through its provider.
    /// </summary>
    [Fact]
    public async Task CreateSample_WithProvider_ShouldSampleCollectionElement()
    {
        var factory = new DefaultMessageSampleFactory([new GuardedBoxProvider(500)]);

        var sample = await factory.CreateSampleAsync(typeof(List<GuardedBox>)).ConfigureAwait(false);

        var list = sample.Should().BeAssignableTo<IReadOnlyList<GuardedBox>>().Subject;
        list.Should().ContainSingle().Which.Code.Should().Be(500);
    }

    /// <summary>
    ///     Prefers the first claiming provider in registration order.
    /// </summary>
    [Fact]
    public async Task CreateSample_FirstClaimingProvider_ShouldWin()
    {
        var factory = new DefaultMessageSampleFactory(
            [new GuardedBoxProvider(500), new GuardedBoxProvider(700)]);

        var sample = await factory.CreateSampleAsync(typeof(GuardedBox)).ConfigureAwait(false);

        sample.Should().BeOfType<GuardedBox>().Which.Code.Should().Be(500);
    }

    /// <summary>
    ///     Skips a provider whose guard throws and uses the next one.
    /// </summary>
    [Fact]
    public async Task CreateSample_ThrowingCanCreate_ShouldFallThroughToNextProvider()
    {
        var factory = new DefaultMessageSampleFactory(
            [new ThrowingCanCreateProvider(), new GuardedBoxProvider(500)]);

        var sample = await factory.CreateSampleAsync(typeof(GuardedBox)).ConfigureAwait(false);

        sample.Should().BeOfType<GuardedBox>().Which.Code.Should().Be(500);
    }

    /// <summary>
    ///     Prefers an exact registered sample over a claiming provider.
    /// </summary>
    [Fact]
    public async Task CreateSample_RegisteredSample_ShouldWinOverProvider()
    {
        var factory = new DefaultMessageSampleFactory(
            new Dictionary<Type, Func<object?>>
            {
                [typeof(GuardedBox)] = () => new GuardedBox(600),
            },
            [new GuardedBoxProvider(500)]);

        var sample = await factory.CreateSampleAsync(typeof(GuardedBox)).ConfigureAwait(false);

        sample.Should().BeOfType<GuardedBox>().Which.Code.Should().Be(600);
    }

    /// <summary>
    ///     Diagnoses a throwing provider naming the provider and the failure.
    /// </summary>
    [Fact]
    public async Task CreateSample_ThrowingProvider_ShouldDiagnoseWithProviderName()
    {
        var factory = new DefaultMessageSampleFactory([new ThrowingProvider()]);

        var sample = await factory.CreateSampleAsync(typeof(GuardedBox)).ConfigureAwait(false);
        var failure = await factory.DescribeFailureAsync(typeof(GuardedBox)).ConfigureAwait(false);

        sample.Should().BeNull();
        failure.Should().NotBeNull();
        failure!.FailedType.Should().Be<GuardedBox>();
        failure.Reason.Should().Contain(nameof(ThrowingProvider));
        failure.Reason.Should().Contain("The vault is sealed");
    }

    /// <summary>
    ///     Diagnoses a provider that answers no value.
    /// </summary>
    [Fact]
    public async Task CreateSample_NullProvider_ShouldDiagnose()
    {
        var factory = new DefaultMessageSampleFactory([new NullProvider()]);

        var sample = await factory.CreateSampleAsync(typeof(GuardedBox)).ConfigureAwait(false);
        var failure = await factory.DescribeFailureAsync(typeof(GuardedBox)).ConfigureAwait(false);

        sample.Should().BeNull();
        failure.Should().NotBeNull();
        failure!.Reason.Should().Contain("returned no value");
    }

    /// <summary>
    ///     Diagnoses a provider that answers an unassignable value.
    /// </summary>
    [Fact]
    public async Task CreateSample_MismatchedProvider_ShouldDiagnose()
    {
        var factory = new DefaultMessageSampleFactory([new MismatchedProvider()]);

        var sample = await factory.CreateSampleAsync(typeof(GuardedBox)).ConfigureAwait(false);
        var failure = await factory.DescribeFailureAsync(typeof(GuardedBox)).ConfigureAwait(false);

        sample.Should().BeNull();
        failure.Should().NotBeNull();
        failure!.Reason.Should().Contain("not assignable");
    }

    /// <summary>
    ///     Observes the member name and depth a nested member is sampled with.
    /// </summary>
    [Fact]
    public async Task CreateSample_Provider_ShouldObserveMemberNameAndDepth()
    {
        var recording = new RecordingProvider();
        var factory = new DefaultMessageSampleFactory([recording]);

        var root = await factory.CreateSampleAsync(typeof(GuardedBox)).ConfigureAwait(false);

        root.Should().BeOfType<GuardedBox>();
        recording.Contexts.Should().ContainSingle();
        recording.Contexts[0].MemberName.Should().BeNull();
        recording.Contexts[0].Depth.Should().Be(0);
        recording.Contexts[0].TargetType.Should().Be<GuardedBox>();

        recording.Contexts.Clear();

        var nested = await factory.CreateSampleAsync(typeof(OrderWithBox)).ConfigureAwait(false);

        nested.Should().BeOfType<OrderWithBox>();
        recording.Contexts.Should().NotBeEmpty();
        recording.Contexts.Should().AllSatisfy(context =>
        {
            context.MemberName.Should().Be(nameof(OrderWithBox.Box));
            context.Depth.Should().Be(1);
        });
    }

    /// <summary>
    ///     Builds a wrapper through nested delegation back into the factory.
    /// </summary>
    [Fact]
    public async Task CreateSample_Provider_ShouldDelegateNestedCreation()
    {
        var factory = new DefaultMessageSampleFactory(
            [new DelegatingOrderProvider(), new GuardedBoxProvider(500)]);

        var sample = await factory.CreateSampleAsync(typeof(OrderWithBox)).ConfigureAwait(false);

        sample.Should().BeOfType<OrderWithBox>().Which.Box.Code.Should().Be(500);
    }

    /// <summary>
    ///     Composes a provider through the module builder.
    /// </summary>
    [Fact]
    public async Task AddSampleProvider_ThroughBuilder_ShouldSample()
    {
        using var provider = Build(messaging => messaging
            .AddSampleProvider(new GuardedBoxProvider(500)));

        var factory = provider.GetRequiredService<IMessageSampleFactory>();
        var sample = await factory.CreateSampleAsync(typeof(OrderWithBox)).ConfigureAwait(false);

        sample.Should().BeOfType<OrderWithBox>().Which.Box.Code.Should().Be(500);
    }

    /// <summary>
    ///     Composes providers through the generic and type overloads.
    /// </summary>
    [Fact]
    public async Task AddSampleProvider_WithGenericAndTypeOverloads_ShouldSample()
    {
        using var generic = Build(messaging => messaging
            .AddSampleProvider<FixedGuardedBoxProvider>());

        var genericSample = await generic.GetRequiredService<IMessageSampleFactory>()
            .CreateSampleAsync(typeof(GuardedBox)).ConfigureAwait(false);

        genericSample.Should().BeOfType<GuardedBox>().Which.Code.Should().Be(500);

#pragma warning disable CA2263 // The type overload is the behavior under test; the generic overload is covered above.
        using var byType = Build(messaging => messaging
            .AddSampleProvider(typeof(FixedGuardedBoxProvider)));
#pragma warning restore CA2263

        var typeSample = await byType.GetRequiredService<IMessageSampleFactory>()
            .CreateSampleAsync(typeof(GuardedBox)).ConfigureAwait(false);

        typeSample.Should().BeOfType<GuardedBox>().Which.Code.Should().Be(500);
    }

    /// <summary>
    ///     Fails composition when providers meet a custom factory.
    /// </summary>
    [Fact]
    public void AddSampleProvider_WithCustomFactory_ShouldFailComposition()
    {
        var act = () => Build(messaging => messaging
            .AddSampleProvider(new GuardedBoxProvider(500))
            .UseMessageSampleFactoryInstance(new NullSampleFactory()));

        act.Should().Throw<LiteBusConfigurationException>()
            .WithMessage("*AddSampleProvider*custom factory*silently ignored*");
    }

    /// <summary>
    ///     Builds a provider over the messaging configuration under test.
    /// </summary>
    /// <param name="messaging">The messaging configuration under test.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider Build(Action<MessageModuleBuilder> messaging)
    {
        return new ServiceCollection()
            .AddLiteBus(registry => registry.AddMessaging(messaging))
            .BuildServiceProvider();
    }

    /// <summary>
    ///     A box guarded beyond any general rule, sampled only through a provider or a registered sample.
    /// </summary>
    private sealed class GuardedBox
    {
        /// <summary>
        ///     Initializes a box, accepting codes above one hundred only.
        /// </summary>
        /// <param name="code">The box code.</param>
        public GuardedBox(int code)
        {
            if (code <= 100)
            {
                throw new ArgumentException("The code must exceed one hundred.", nameof(code));
            }

            Code = code;
        }

        /// <summary>
        ///     Gets the box code.
        /// </summary>
        public int Code { get; }
    }

    /// <summary>
    ///     A record holding a guarded box in its constructor.
    /// </summary>
    /// <param name="Box">The guarded box.</param>
    private sealed record OrderWithBox(GuardedBox Box);

    /// <summary>
    ///     A holder with a writable guarded box property.
    /// </summary>
    private sealed class Shipment
    {
        /// <summary>
        ///     Gets or sets the guarded box.
        /// </summary>
        public GuardedBox? Box { get; set; }
    }

    /// <summary>
    ///     Supplies guarded boxes with one configured code.
    /// </summary>
    private sealed class GuardedBoxProvider : IMessageSampleValueProvider
    {
        /// <summary>
        ///     The code supplied boxes carry.
        /// </summary>
        private readonly int _code;

        /// <summary>
        ///     Initializes a new instance of the <see cref="GuardedBoxProvider" /> class.
        /// </summary>
        /// <param name="code">The code supplied boxes carry.</param>
        public GuardedBoxProvider(int code)
        {
            _code = code;
        }

        /// <inheritdoc />
        public bool CanCreate(Type type)
        {
            return type == typeof(GuardedBox);
        }

        /// <inheritdoc />
        public object? Create(Type type, MessageSampleContext context)
        {
            return new GuardedBox(_code);
        }
    }

    /// <summary>
    ///     Supplies guarded boxes with a fixed code through a parameterless constructor.
    /// </summary>
    private sealed class FixedGuardedBoxProvider : IMessageSampleValueProvider
    {
        /// <inheritdoc />
        public bool CanCreate(Type type)
        {
            return type == typeof(GuardedBox);
        }

        /// <inheritdoc />
        public object? Create(Type type, MessageSampleContext context)
        {
            return new GuardedBox(500);
        }
    }

    /// <summary>
    ///     Refuses every type by throwing from its guard.
    /// </summary>
    private sealed class ThrowingCanCreateProvider : IMessageSampleValueProvider
    {
        /// <inheritdoc />
        public bool CanCreate(Type type)
        {
            throw new InvalidOperationException("The guard is broken.");
        }

        /// <inheritdoc />
        public object? Create(Type type, MessageSampleContext context)
        {
            return null;
        }
    }

    /// <summary>
    ///     Claims guarded boxes but throws while creating them.
    /// </summary>
    private sealed class ThrowingProvider : IMessageSampleValueProvider
    {
        /// <inheritdoc />
        public bool CanCreate(Type type)
        {
            return type == typeof(GuardedBox);
        }

        /// <inheritdoc />
        public object? Create(Type type, MessageSampleContext context)
        {
            throw new InvalidOperationException("The vault is sealed.");
        }
    }

    /// <summary>
    ///     Claims guarded boxes but answers no value.
    /// </summary>
    private sealed class NullProvider : IMessageSampleValueProvider
    {
        /// <inheritdoc />
        public bool CanCreate(Type type)
        {
            return type == typeof(GuardedBox);
        }

        /// <inheritdoc />
        public object? Create(Type type, MessageSampleContext context)
        {
            return null;
        }
    }

    /// <summary>
    ///     Claims guarded boxes but answers an unassignable value.
    /// </summary>
    private sealed class MismatchedProvider : IMessageSampleValueProvider
    {
        /// <inheritdoc />
        public bool CanCreate(Type type)
        {
            return type == typeof(GuardedBox);
        }

        /// <inheritdoc />
        public object? Create(Type type, MessageSampleContext context)
        {
            return "not-a-box";
        }
    }

    /// <summary>
    ///     Records the context each claimed sampling runs with.
    /// </summary>
    private sealed class RecordingProvider : IMessageSampleValueProvider
    {
        /// <summary>
        ///     Gets the contexts observed in creation order.
        /// </summary>
        public List<MessageSampleContext> Contexts { get; } = [];

        /// <inheritdoc />
        public bool CanCreate(Type type)
        {
            return type == typeof(GuardedBox);
        }

        /// <inheritdoc />
        public object? Create(Type type, MessageSampleContext context)
        {
            Contexts.Add(context);

            return new GuardedBox(500);
        }
    }

    /// <summary>
    ///     Builds orders by delegating the nested box back into the factory.
    /// </summary>
    private sealed class DelegatingOrderProvider : IMessageSampleValueProvider
    {
        /// <inheritdoc />
        public bool CanCreate(Type type)
        {
            return type == typeof(OrderWithBox);
        }

        /// <inheritdoc />
        public object? Create(Type type, MessageSampleContext context)
        {
            var box = (GuardedBox?) context.CreateNestedSample(typeof(GuardedBox));

            if (box is null)
            {
                return null;
            }

            return new OrderWithBox(box);
        }
    }

    /// <summary>
    ///     A sample factory that samples nothing.
    /// </summary>
    private sealed class NullSampleFactory : IMessageSampleFactory
    {
        /// <inheritdoc />
        public ValueTask<object?> CreateSampleAsync(Type messageType, CancellationToken cancellationToken = default)
        {
            return new ValueTask<object?>((object?) null);
        }
    }
}
