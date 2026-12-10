using System.Collections;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Mediator.UnitTests.Serialization;

/// <summary>
///     Verifies leaf, array, dictionary, collection, and provider paths in <see cref="DefaultMessageSampleFactory" />.
/// </summary>
public sealed class MessageSampleFactoryCoverageTests
{
    [Fact]
    public async Task CreateSampleAsync_SamplesAllBuiltInLeafAndEnumTypes()
    {
        var factory = new DefaultMessageSampleFactory();

        var sample = await factory.CreateSampleAsync(typeof(AllLeavesMessage)).ConfigureAwait(false);

        var typed = sample.Should().BeOfType<AllLeavesMessage>().Subject;
        typed.Flag.Should().BeTrue();
        typed.Letter.Should().Be('s');
        typed.When.Should().Be(new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc));
        typed.WhenOffset.Should().Be(new DateTimeOffset(new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc)));
        typed.Duration.Should().Be(TimeSpan.FromHours(1));
        typed.Day.Should().Be(new DateOnly(2024, 5, 6));
        typed.Clock.Should().Be(new TimeOnly(7, 8, 9));
        typed.Link.Should().Be(new Uri("https://example.com/sample"));
        typed.Release.Should().Be(new Version(1, 2));
        typed.State.Should().Be(SampleEnum.First);
        typed.EmptyState.Should().Be((EmptyEnum) 0);
        typed.NullableCount.Should().Be(1);
    }

    [Fact]
    public async Task CreateSampleAsync_SamplesSingleDimensionalArrayAndRejectsMultiDimensionalArray()
    {
        var factory = new DefaultMessageSampleFactory();

        var valid = await factory.CreateSampleAsync(typeof(string[])).ConfigureAwait(false);
        var array = valid.Should().BeOfType<string[]>().Subject;
        array.Should().ContainSingle().Which.Should().Be("sample");

        var multiDim = await factory.CreateSampleAsync(typeof(int[,])).ConfigureAwait(false);
        multiDim.Should().BeNull();

        var failure = await factory.DescribeFailureAsync(typeof(int[,])).ConfigureAwait(false);
        failure.Should().NotBeNull();
        failure!.Reason.Should().Contain("single-dimensional");

        var unsampleableElement = await factory.DescribeFailureAsync(typeof(UnsampleableLeaf[])).ConfigureAwait(false);
        unsampleableElement.Should().NotBeNull();
    }

    [Fact]
    public async Task CreateSampleAsync_SamplesDictionariesAndReportsUnsampleableKeyOrValue()
    {
        var factory = new DefaultMessageSampleFactory();

        var sample = await factory.CreateSampleAsync(typeof(DictionaryEnvelope)).ConfigureAwait(false);
        var typed = sample.Should().BeOfType<DictionaryEnvelope>().Subject;
        typed.Counts.Should().ContainKey("sample").WhoseValue.Should().Be(1);
        typed.Links.Should().ContainKey("sample").WhoseValue.Should().Be(new Uri("https://example.com/sample"));

        var customDict = await factory.CreateSampleAsync(typeof(CustomStringMap)).ConfigureAwait(false);
        customDict.Should().BeOfType<Dictionary<string, string>>().Which.Should().ContainKey("sample");

        var interfaceFailure = await factory.DescribeFailureAsync(typeof(IReadOnlyDictionary<string, Uri>)).ConfigureAwait(false);
        interfaceFailure.Should().NotBeNull();
        interfaceFailure!.Reason.Should().Contain("interfaces");

        var badKey = await factory.DescribeFailureAsync(typeof(BadKeyDictionaryEnvelope)).ConfigureAwait(false);
        badKey.Should().NotBeNull();
        badKey!.MemberPath.Should().Contain("[key]");

        var badValue = await factory.DescribeFailureAsync(typeof(BadValueDictionaryEnvelope)).ConfigureAwait(false);
        badValue.Should().NotBeNull();
        badValue!.MemberPath.Should().Contain("[value]");
    }

    [Fact]
    public async Task CreateSampleAsync_SamplesHashSetAndCustomAddCollection()
    {
        var factory = new DefaultMessageSampleFactory();

        var set = await factory.CreateSampleAsync(typeof(HashSet<string>)).ConfigureAwait(false);
        set.Should().BeOfType<HashSet<string>>().Which.Should().ContainSingle().Which.Should().Be("sample");

        var customBag = await factory.CreateSampleAsync(typeof(CustomAddBag)).ConfigureAwait(false);
        customBag.Should().BeOfType<CustomAddBag>().Which.Items.Should().ContainSingle().Which.Should().Be("sample");
    }

    [Fact]
    public async Task CreateSampleAsync_UsesProvidersAndToleratesThrowingProviderGuards()
    {
        var factory = new DefaultMessageSampleFactory(
            [
                new ThrowingGuardProvider(),
                new CustomTokenProvider(),
            ]);

        var sample = await factory.CreateSampleAsync(typeof(ProviderEnvelope)).ConfigureAwait(false);

        var typed = sample.Should().BeOfType<ProviderEnvelope>().Subject;
        typed.Token.Value.Should().Be("from-provider");
        typed.Nested.Token.Value.Should().Be("from-provider");
    }

    private enum SampleEnum
    {
        First = 1,
        Second = 2,
    }

    private enum EmptyEnum
    {
    }

    private sealed record AllLeavesMessage(
        bool Flag,
        char Letter,
        DateTime When,
        DateTimeOffset WhenOffset,
        TimeSpan Duration,
        DateOnly Day,
        TimeOnly Clock,
        Uri Link,
        Version Release,
        SampleEnum State,
        EmptyEnum EmptyState,
        int? NullableCount);

    private sealed class UnsampleableLeaf
    {
        private UnsampleableLeaf()
        {
        }
    }

    private sealed class CustomStringMap : Dictionary<string, string>
    {
    }

    private sealed record DictionaryEnvelope(
        Dictionary<string, int> Counts,
        Dictionary<string, Uri> Links);

    private sealed record BadKeyDictionaryEnvelope(Dictionary<UnsampleableLeaf, string> Items);

    private sealed record BadValueDictionaryEnvelope(Dictionary<string, UnsampleableLeaf> Items);

    private sealed class CustomAddBag : IEnumerable<string>
    {
        public List<string> Items { get; } = [];

        public void Add(string item)
        {
            Items.Add(item);
        }

        public IEnumerator<string> GetEnumerator()
        {
            return Items.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    private sealed class CustomToken
    {
        private CustomToken(string value)
        {
            Value = value;
        }

        public string Value { get; }

        internal static CustomToken Mint(string value)
        {
            return new CustomToken(value);
        }
    }

    private sealed record NestedTokenHolder(CustomToken Token);

    private sealed record ProviderEnvelope(CustomToken Token, NestedTokenHolder Nested);

    private sealed class ThrowingGuardProvider : IMessageSampleValueProvider
    {
        public bool CanCreate(Type type)
        {
            throw new InvalidOperationException("Guard failed.");
        }

        public object? Create(Type type, MessageSampleContext context)
        {
            return null;
        }
    }

    private sealed class CustomTokenProvider : IMessageSampleValueProvider
    {
        public bool CanCreate(Type type)
        {
            return type == typeof(CustomToken);
        }

        public object? Create(Type type, MessageSampleContext context)
        {
            return CustomToken.Mint("from-provider");
        }
    }
}
