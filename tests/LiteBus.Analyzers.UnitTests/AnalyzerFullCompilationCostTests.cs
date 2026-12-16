using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using LiteBus.Analyzers.Analysis;
using LiteBus.Auditing.Abstractions;
using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using LiteBus.Inbox.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Queries.Abstractions;
using LiteBus.Transport.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit.Abstractions;

namespace LiteBus.Analyzers.UnitTests;

/// <summary>
///     Proves every LiteBus analyzer stays cheap across a whole compilation, including compilations with no LiteBus
///     references, and that referenced assemblies are scanned at most once per compilation.
/// </summary>
public sealed class AnalyzerFullCompilationCostTests
{
    /// <summary>
    ///     The number of generated LiteBus files in the full-compilation test.
    /// </summary>
    private const int FullCompilationFileCount = 200;

    /// <summary>
    ///     The number of plain files in the non-LiteBus compilation test.
    /// </summary>
    private const int NonLiteBusFileCount = 500;

    /// <summary>
    ///     The number of generated LiteBus files in the compilation cache instrumentation test.
    /// </summary>
    private const int InstrumentationFileCount = 10;

    /// <summary>
    ///     The number of types declared by the synthetic third-party assembly.
    /// </summary>
    private const int ThirdPartyTypeCount = 500;

    /// <summary>
    ///     The assembly name of the synthetic third-party assembly, which references no LiteBus assembly.
    /// </summary>
    private const string ThirdPartyAssemblyName = "ThirdPartyCostLibrary";

    /// <summary>
    ///     The assembly name of the synthetic LiteBus contracts assembly.
    /// </summary>
    private const string ContractsAssemblyName = "CostContracts";

    /// <summary>
    ///     The maximum acceptable wall-clock time for one full-compilation analysis after warmup.
    /// </summary>
    private static readonly TimeSpan MaxFullCompilationTime = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     The maximum acceptable execution time for one analyzer across the full compilation.
    /// </summary>
    private static readonly TimeSpan MaxPerAnalyzerTime = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     The maximum acceptable wall-clock time for one analysis of the non-LiteBus compilation after warmup.
    /// </summary>
    private static readonly TimeSpan MaxNonLiteBusTime = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     The maximum acceptable combined per-analyzer execution time over the non-LiteBus compilation.
    /// </summary>
    private static readonly TimeSpan MaxNonLiteBusTelemetrySum = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     The source of the synthetic LiteBus contracts assembly, declaring one command and its handler.
    /// </summary>
    private const string ContractsAssemblySource = """
                                                    using System.Threading;
                                                    using System.Threading.Tasks;
                                                    using LiteBus.Commands.Abstractions;

                                                    namespace CostContracts;

                                                    public sealed record ContractsCommand : ICommand;

                                                    public sealed class ContractsCommandHandler : ICommandHandler<ContractsCommand>
                                                    {
                                                        public Task HandleAsync(ContractsCommand command, CancellationToken cancellationToken = default)
                                                            => Task.CompletedTask;
                                                    }
                                                    """;

    /// <summary>
    ///     Writes per-analyzer timings to the test output.
    /// </summary>
    private readonly ITestOutputHelper _output;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AnalyzerFullCompilationCostTests"/> class.
    /// </summary>
    /// <param name="output">The test output helper.</param>
    public AnalyzerFullCompilationCostTests(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>
    ///     Verifies that a full compilation with the opt-in rules enabled in an <c>.editorconfig</c> stays within a
    ///     bounded time, with a synthetic third-party assembly and a synthetic LiteBus contracts assembly referenced.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public async Task FullCompilationWithEditorConfigRules_StaysWithinBoundedTime()
    {
        var analyzers = DiscoverAnalyzers();

        Assert.True(
            analyzers.Length >= 29,
            FormattableString.Invariant($"Expected at least 29 LiteBus analyzers but discovered {analyzers.Length}."));

        var thirdPartyReference = AnalyzerTest.CompileToMetadataReference(
            ThirdPartyAssemblyName,
            GenerateThirdPartySource(ThirdPartyTypeCount));
        var contractsReference = AnalyzerTest.CompileToMetadataReference(
            ContractsAssemblyName,
            ContractsAssemblySource,
            MetadataReference.CreateFromFile(typeof(ICommand).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(HandlerPriorityAttribute).Assembly.Location));

        var sources = LiteBusSourceGenerator.Generate(FullCompilationFileCount);
        var compilation = await CreateCompilationAsync(sources, thirdPartyReference, contractsReference).ConfigureAwait(false);
        AssertNoCompileErrors(compilation);

        var options = new CompilationWithAnalyzersOptions(
            options: new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty, CreateEditorConfigOptionsProvider()),
            onAnalyzerException: null,
            concurrentAnalysis: true,
            logAnalyzerExecutionTime: true);
        var withAnalyzers = new CompilationWithAnalyzers(compilation, analyzers, options);

        await withAnalyzers.GetAllDiagnosticsAsync(CancellationToken.None).ConfigureAwait(false);

        var stopwatch = Stopwatch.StartNew();
        var diagnostics = await withAnalyzers.GetAllDiagnosticsAsync(CancellationToken.None).ConfigureAwait(false);
        stopwatch.Stop();

        var telemetryResult = await new CompilationWithAnalyzers(compilation, analyzers, options)
            .GetAnalysisResultAsync(CancellationToken.None)
            .ConfigureAwait(false);
        var timings = analyzers
            .ToDictionary(
                analyzer => analyzer,
                analyzer => telemetryResult.AnalyzerTelemetryInfo.TryGetValue(analyzer, out var telemetry)
                    ? telemetry.ExecutionTime
                    : TimeSpan.Zero)
            .ToImmutableDictionary();

        WriteTimings(analyzers, timings);
        _output.WriteLine(FormattableString.Invariant($"Full compilation of {FullCompilationFileCount} files took {stopwatch.Elapsed.TotalMilliseconds:F1} ms after warmup."));

        Assert.True(
            stopwatch.Elapsed <= MaxFullCompilationTime,
            FormattableString.Invariant($"Full compilation analysis took {stopwatch.Elapsed.TotalMilliseconds:F1} ms, above the {MaxFullCompilationTime.TotalMilliseconds:F0} ms bound."));
        Assert.All(
            analyzers,
            analyzer => Assert.True(
                timings[analyzer] <= MaxPerAnalyzerTime,
                FormattableString.Invariant($"{analyzer.GetType().FullName} took {timings[analyzer].TotalMilliseconds:F1} ms, above the {MaxPerAnalyzerTime.TotalMilliseconds:F0} ms bound.")));

        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.MissingAuditDeclaration);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.MissingDeclaration);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.NestedMediationInCommandHandler);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.ExternalSideEffectInCommandHandler);
    }

    /// <summary>
    ///     Verifies that a compilation with no LiteBus references keeps the combined analyzer time near zero.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public async Task NonLiteBusCompilation_CombinedAnalyzerTimeStaysNearZero()
    {
        var analyzers = DiscoverAnalyzers();
        var sources = GeneratePlainSources(NonLiteBusFileCount);
        var references = await AnalyzerTest.Net10ReferenceAssemblies
            .ResolveAsync(LanguageNames.CSharp, CancellationToken.None)
            .ConfigureAwait(false);
        var compilation = CSharpCompilation.Create(
            "PlainCostCompilation",
            sources.Select((source, index) => CSharpSyntaxTree.ParseText(source, path: $"/0/Test{index}.cs")),
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        AssertNoCompileErrors(compilation);

        var options = new CompilationWithAnalyzersOptions(
            options: new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty),
            onAnalyzerException: null,
            concurrentAnalysis: true,
            logAnalyzerExecutionTime: true);
        var withAnalyzers = new CompilationWithAnalyzers(compilation, analyzers, options);

        await withAnalyzers.GetAllDiagnosticsAsync(CancellationToken.None).ConfigureAwait(false);

        var stopwatch = Stopwatch.StartNew();
        var diagnostics = await withAnalyzers.GetAllDiagnosticsAsync(CancellationToken.None).ConfigureAwait(false);
        stopwatch.Stop();

        var telemetryResult = await new CompilationWithAnalyzers(compilation, analyzers, options)
            .GetAnalysisResultAsync(CancellationToken.None)
            .ConfigureAwait(false);
        var timings = analyzers
            .ToDictionary(
                analyzer => analyzer,
                analyzer => telemetryResult.AnalyzerTelemetryInfo.TryGetValue(analyzer, out var telemetry)
                    ? telemetry.ExecutionTime
                    : TimeSpan.Zero)
            .ToImmutableDictionary();
        var telemetrySum = timings.Values.Aggregate(TimeSpan.Zero, (sum, elapsed) => sum + elapsed);

        WriteTimings(analyzers, timings);
        _output.WriteLine(FormattableString.Invariant($"Non-LiteBus compilation of {NonLiteBusFileCount} files took {stopwatch.Elapsed.TotalMilliseconds:F1} ms wall clock and {telemetrySum.TotalMilliseconds:F1} ms combined analyzer time after warmup."));

        Assert.True(
            stopwatch.Elapsed <= MaxNonLiteBusTime,
            FormattableString.Invariant($"Non-LiteBus analysis took {stopwatch.Elapsed.TotalMilliseconds:F1} ms, above the {MaxNonLiteBusTime.TotalMilliseconds:F0} ms bound."));
        Assert.True(
            telemetrySum <= MaxNonLiteBusTelemetrySum,
            FormattableString.Invariant($"Combined analyzer time over the non-LiteBus compilation was {telemetrySum.TotalMilliseconds:F1} ms, above the {MaxNonLiteBusTelemetrySum.TotalMilliseconds:F0} ms bound."));
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id.StartsWith("LB", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Verifies that the shared compilation cache scans referenced assemblies at most once per compilation and
    ///     never scans a third-party assembly or a framework assembly.
    /// </summary>
    /// <returns>A task that completes when verification finishes.</returns>
    [Fact]
    public async Task CompilationCache_ScansReferencedAssembliesOnceAndSkipsThirdPartyAndFrameworkAssemblies()
    {
        var analyzers = DiscoverAnalyzers();
        var thirdPartyReference = AnalyzerTest.CompileToMetadataReference(
            ThirdPartyAssemblyName,
            GenerateThirdPartySource(ThirdPartyTypeCount));
        var contractsReference = AnalyzerTest.CompileToMetadataReference(
            ContractsAssemblyName,
            ContractsAssemblySource,
            MetadataReference.CreateFromFile(typeof(ICommand).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(HandlerPriorityAttribute).Assembly.Location));

        var compilation = await CreateCompilationAsync(
            LiteBusSourceGenerator.Generate(InstrumentationFileCount),
            thirdPartyReference,
            contractsReference).ConfigureAwait(false);
        AssertNoCompileErrors(compilation);

        var options = new CompilationWithAnalyzersOptions(
            options: new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty),
            onAnalyzerException: null,
            concurrentAnalysis: true,
            logAnalyzerExecutionTime: true);
        var withAnalyzers = new CompilationWithAnalyzers(compilation, analyzers, options);

        await withAnalyzers.GetAllDiagnosticsAsync(CancellationToken.None).ConfigureAwait(false);

        var cache = LiteBusCompilationCache.Get(compilation);
        var firstIndex = cache.GetReferencedAssemblyIndex();
        var secondIndex = cache.GetReferencedAssemblyIndex();
        _ = cache.GetDeclaringAttributesByValueType();
        _ = cache.GetDeclaringAttributesByValueType();

        Assert.Equal(1, cache.ReferencedAssemblyWalkCount);
        Assert.Equal(1, cache.DeclaringAttributeWalkCount);
        Assert.Same(firstIndex, secondIndex);

        var eligible = cache.GetLiteBusReferencingAssemblies();
        Assert.Single(eligible);
        Assert.Contains(eligible, assembly => string.Equals(assembly.Name, ContractsAssemblyName, StringComparison.Ordinal));
        Assert.DoesNotContain(eligible, assembly => string.Equals(assembly.Name, ThirdPartyAssemblyName, StringComparison.Ordinal));
        Assert.All(
            eligible,
            assembly => Assert.False(
                assembly.Name.StartsWith("System", StringComparison.Ordinal)
                || assembly.Name.StartsWith("Microsoft", StringComparison.Ordinal)
                || assembly.Name.StartsWith("LiteBus", StringComparison.Ordinal),
                FormattableString.Invariant($"Eligible assembly '{assembly.Name}' must not be a framework or LiteBus assembly.")));
        Assert.Equal(eligible.Length, cache.ScannedReferencedAssemblyCount);
        Assert.Equal(eligible.Length, firstIndex.ScannedAssemblyCount);

        var declaring = cache.GetDeclaringAttributeAssemblies();
        Assert.DoesNotContain(declaring, assembly => string.Equals(assembly.Name, ThirdPartyAssemblyName, StringComparison.Ordinal));
        Assert.All(
            declaring,
            assembly => Assert.False(
                assembly.Name.StartsWith("System", StringComparison.Ordinal)
                || assembly.Name.StartsWith("Microsoft", StringComparison.Ordinal),
                FormattableString.Invariant($"Declaring assembly '{assembly.Name}' must not be a framework assembly.")));
    }

    /// <summary>
    ///     Discovers every LiteBus analyzer by reflection.
    /// </summary>
    /// <returns>The analyzer instances.</returns>
    private static ImmutableArray<DiagnosticAnalyzer> DiscoverAnalyzers()
    {
        return typeof(DiagnosticDescriptors).Assembly
            .GetTypes()
            .Where(type => !type.IsAbstract
                && typeof(DiagnosticAnalyzer).IsAssignableFrom(type)
                && type.GetCustomAttribute<DiagnosticAnalyzerAttribute>() is not null)
            .Select(type => (DiagnosticAnalyzer) Activator.CreateInstance(type)!)
            .OrderBy(analyzer => analyzer.GetType().FullName, StringComparer.Ordinal)
            .ToImmutableArray();
    }

    /// <summary>
    ///     Builds a compilation of generated LiteBus files with the LiteBus contract assemblies referenced.
    /// </summary>
    /// <param name="sources">The source files, without markup.</param>
    /// <param name="additionalReferences">Additional metadata references for the compilation.</param>
    /// <returns>The compilation.</returns>
    private static async Task<CSharpCompilation> CreateCompilationAsync(
        IReadOnlyList<string> sources,
        params MetadataReference[] additionalReferences)
    {
        var references = await AnalyzerTest.Net10ReferenceAssemblies
            .ResolveAsync(LanguageNames.CSharp, CancellationToken.None)
            .ConfigureAwait(false);

        var liteBusReferences = new[]
            {
                typeof(ICommand), typeof(IEvent), typeof(IQuery<>), typeof(IInbox), typeof(IOutbox),
                typeof(HandlerPriorityAttribute), typeof(MessageContractAttribute), typeof(ITransportPublisher),
                typeof(AuditedAttribute)
            }
            .Select(type => type.Assembly.Location)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(location => (MetadataReference) MetadataReference.CreateFromFile(location));

        var specificDiagnosticOptions = new Dictionary<string, ReportDiagnostic>(StringComparer.Ordinal)
        {
            [DiagnosticIds.MissingAuditDeclaration] = ReportDiagnostic.Warn,
            [DiagnosticIds.MissingDeclaration] = ReportDiagnostic.Warn,
            [DiagnosticIds.NestedMediationInCommandHandler] = ReportDiagnostic.Warn,
            [DiagnosticIds.ExternalSideEffectInCommandHandler] = ReportDiagnostic.Warn
        };

        return CSharpCompilation.Create(
            "LiteBusFullCostCompilation",
            sources.Select((source, index) => CSharpSyntaxTree.ParseText(source, path: $"/0/Test{index}.cs")),
            references.Concat(liteBusReferences).Concat(additionalReferences),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                specificDiagnosticOptions: specificDiagnosticOptions));
    }

    /// <summary>
    ///     Creates the <c>.editorconfig</c> options enabling the opt-in declaration and handler rules.
    /// </summary>
    /// <returns>The options provider serving the fixed editorconfig values.</returns>
    private static AnalyzerConfigOptionsProvider CreateEditorConfigOptionsProvider()
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["dotnet_diagnostic.LB1018.severity"] = "warning",
            ["dotnet_diagnostic.LB1020.severity"] = "warning",
            ["litebus_required_declarations"] = "LiteBus.Messaging.Abstractions.IdempotencyDeclaration, LiteBus.Auditing.Abstractions.AuditDeclaration, LiteBus.Messaging.Abstractions.Tenancy.TenancyDeclaration",
            ["litebus_forbid_nested_commands"] = "true",
            ["dotnet_diagnostic.LB1024.severity"] = "warning"
        };

        return new EditorConfigOptionsProvider(values);
    }

    /// <summary>
    ///     Generates one third-party source file declaring the requested number of plain types.
    /// </summary>
    /// <param name="typeCount">The number of types to declare.</param>
    /// <returns>The generated source.</returns>
    private static string GenerateThirdPartySource(int typeCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(typeCount, 1);

        var lines = new List<string>(typeCount + 2) { "namespace ThirdPartyCost;", string.Empty };

        for (var index = 0; index < typeCount; index++)
        {
            lines.Add(FormattableString.Invariant($"public sealed class ThirdPartyType{index:D4} {{ public int Value {{ get; set; }} }}"));
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    ///     Generates plain source files that reference no LiteBus type.
    /// </summary>
    /// <param name="fileCount">The number of files to generate.</param>
    /// <returns>The generated sources, one per file.</returns>
    private static IReadOnlyList<string> GeneratePlainSources(int fileCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fileCount, 1);

        var sources = new string[fileCount];

        for (var index = 0; index < fileCount; index++)
        {
            var id = index.ToString("D4", CultureInfo.InvariantCulture);
            sources[index] = string.Join(
                "\n",
                [
                    "namespace PlainCost;",
                    string.Empty,
                    FormattableString.Invariant($"public sealed class PlainType{id} {{ public int Value {{ get; set; }} public string Describe(int input) => input.ToString(); public static PlainType{id} Create() => new(); }}")
                ]);
        }

        return sources;
    }

    /// <summary>
    ///     Verifies that a generated compilation has no compile errors.
    /// </summary>
    /// <param name="compilation">The compilation to check.</param>
    private static void AssertNoCompileErrors(Compilation compilation)
    {
        var errors = compilation.GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Take(10)
            .ToArray();

        Assert.True(
            errors.Length == 0,
            FormattableString.Invariant($"Generated compilation has compile errors: {string.Join("; ", errors.Select(error => error.ToString()))}"));
    }

    /// <summary>
    ///     Writes every per-analyzer time to the test output, slowest first.
    /// </summary>
    /// <param name="analyzers">The measured analyzers.</param>
    /// <param name="timings">The per-analyzer execution times.</param>
    private void WriteTimings(
        ImmutableArray<DiagnosticAnalyzer> analyzers,
        ImmutableDictionary<DiagnosticAnalyzer, TimeSpan> timings)
    {
        _output.WriteLine(FormattableString.Invariant($"LiteBus full-compilation analyzer costs, in milliseconds."));

        foreach (var analyzer in analyzers.OrderByDescending(analyzer => timings[analyzer]))
        {
            _output.WriteLine(FormattableString.Invariant($"{analyzer.GetType().FullName}: {timings[analyzer].TotalMilliseconds:F1} ms"));
        }
    }

    /// <summary>
    ///     Supplies one fixed set of editorconfig values to global options and to every syntax tree.
    /// </summary>
    private sealed class EditorConfigOptionsProvider : AnalyzerConfigOptionsProvider
    {
        /// <summary>
        ///     The fixed editorconfig values served for global and per-tree reads.
        /// </summary>
        private readonly AnalyzerConfigOptions _options;

        /// <summary>
        ///     Initializes a new instance of the <see cref="EditorConfigOptionsProvider"/> class.
        /// </summary>
        /// <param name="values">The editorconfig values to serve.</param>
        public EditorConfigOptionsProvider(IReadOnlyDictionary<string, string> values)
        {
            _options = new EditorConfigOptions(values);
        }

        /// <summary>
        ///     Gets the fixed editorconfig values as global options.
        /// </summary>
        public override AnalyzerConfigOptions GlobalOptions => _options;

        /// <summary>
        ///     Gets the fixed editorconfig values for one syntax tree.
        /// </summary>
        /// <param name="tree">The syntax tree asking for options.</param>
        /// <returns>The fixed editorconfig values.</returns>
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _options;

        /// <summary>
        ///     Gets the fixed editorconfig values for one additional file.
        /// </summary>
        /// <param name="textFile">The additional file asking for options.</param>
        /// <returns>The fixed editorconfig values.</returns>
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _options;
    }

    /// <summary>
    ///     An <see cref="AnalyzerConfigOptions"/> backed by a fixed dictionary.
    /// </summary>
    private sealed class EditorConfigOptions : AnalyzerConfigOptions
    {
        /// <summary>
        ///     The editorconfig values.
        /// </summary>
        private readonly IReadOnlyDictionary<string, string> _values;

        /// <summary>
        ///     Initializes a new instance of the <see cref="EditorConfigOptions"/> class.
        /// </summary>
        /// <param name="values">The editorconfig values.</param>
        public EditorConfigOptions(IReadOnlyDictionary<string, string> values)
        {
            _values = values;
        }

        /// <summary>
        ///     Gets one editorconfig value by key.
        /// </summary>
        /// <param name="key">The option key.</param>
        /// <param name="value">The option value when the key exists.</param>
        /// <returns><see langword="true" /> when the key exists; otherwise, <see langword="false" />.</returns>
        public override bool TryGetValue(string key, out string value)
        {
            if (_values.TryGetValue(key, out var resolved))
            {
                value = resolved;
                return true;
            }

            value = string.Empty;
            return false;
        }
    }
}
