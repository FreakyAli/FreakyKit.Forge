using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using FreakyKit.Forge.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace FreakyKit.Forge.Analyzers.Tests;

/// <summary>
/// Base class providing helpers for analyzer verification.
/// Uses direct compilation + WithAnalyzers() — no external testing SDK required.
/// </summary>
public abstract class AnalyzerTestBase
{
    protected static readonly IReadOnlyList<MetadataReference> BaseReferences = BuildBaseReferences();

    private static IReadOnlyList<MetadataReference> BuildBaseReferences()
    {
        var refs = new List<MetadataReference>();
        var runtimePath = Path.GetDirectoryName(typeof(object).Assembly.Location)!;

        refs.Add(MetadataReference.CreateFromFile(typeof(object).Assembly.Location));

        var runtimeDll = Path.Combine(runtimePath, "System.Runtime.dll");
        if (File.Exists(runtimeDll))
            refs.Add(MetadataReference.CreateFromFile(runtimeDll));

        var netstandard = Path.Combine(runtimePath, "netstandard.dll");
        if (File.Exists(netstandard))
            refs.Add(MetadataReference.CreateFromFile(netstandard));

        refs.Add(MetadataReference.CreateFromFile(typeof(ForgeAttribute).Assembly.Location));

        return refs;
    }

    protected static ImmutableArray<Diagnostic> GetAnalyzerDiagnostics(string source)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source);
        var compilation = CSharpCompilation.Create(
            assemblyName: "AnalyzerTestAssembly",
            syntaxTrees: new[] { syntaxTree },
            references: BaseReferences,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var analyzer = new ForgeAnalyzer();
        var compilationWithAnalyzers = compilation.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(analyzer));

        var diagnostics = compilationWithAnalyzers.GetAnalyzerDiagnosticsAsync(CancellationToken.None).Result;

        // Every analyzer test doubles as a single-ownership check against the generator.
        AssertNoOverlap(diagnostics, RunGenerator(compilation));
        return diagnostics;
    }

    private static ImmutableArray<Diagnostic> RunGenerator(Compilation compilation)
    {
        CSharpGeneratorDriver
            .Create(new FreakyKit.Forge.Generator.ForgeGenerator().AsSourceGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out _, out var generatorDiagnostics);
        return generatorDiagnostics;
    }

    private static void AssertNoOverlap(IEnumerable<Diagnostic> analyzerDiagnostics, IEnumerable<Diagnostic> generatorDiagnostics)
    {
        var overlap = analyzerDiagnostics.Where(d => d.Id.StartsWith("FKF")).Select(d => d.Id)
            .Intersect(generatorDiagnostics.Where(d => d.Id.StartsWith("FKF")).Select(d => d.Id))
            .ToList();
        Assert.True(overlap.Count == 0,
            $"Diagnostic(s) reported by both the analyzer and the generator (users would see them twice): {string.Join(", ", overlap)}");
    }

    protected static void AssertNoDiagnostics(string source)
    {
        var diagnostics = GetAnalyzerDiagnostics(source).Where(d => d.Id.StartsWith("FKF")).ToList();
        Assert.Empty(diagnostics);
    }

    protected static void AssertDiagnosticIds(string source, params string[] expectedIds)
    {
        var actualIds = GetAnalyzerDiagnostics(source)
            .Where(d => d.Id.StartsWith("FKF"))
            .Select(d => d.Id)
            .OrderBy(x => x)
            .ToList();
        var sorted = expectedIds.OrderBy(x => x).ToList();
        Assert.Equal(sorted, actualIds);
    }

    /// <summary>
    /// The analyzer-only helpers can't see generator-owned IDs (the analyzer never reports them), so an
    /// assertion about one would always pass or always fail. Use the <c>AssertToolchain*</c> helpers.
    /// </summary>
    private static void RequireAnalyzerOwned(string id) =>
        Assert.False(ForgeAnalyzer.GeneratorOwnedIds.Contains(id),
            $"{id} is generator-owned; the analyzer never reports it. Use the AssertToolchain* helpers.");

    protected static void AssertContainsDiagnostic(string source, string id)
    {
        RequireAnalyzerOwned(id);
        Assert.Contains(GetAnalyzerDiagnostics(source), d => d.Id == id);
    }

    protected static void AssertNotContainsDiagnostic(string source, string id)
    {
        RequireAnalyzerOwned(id);
        Assert.DoesNotContain(GetAnalyzerDiagnostics(source), d => d.Id == id);
    }

    protected static void AssertDiagnosticSeverity(string source, string id, DiagnosticSeverity expected)
    {
        RequireAnalyzerOwned(id);
        var diag = GetAnalyzerDiagnostics(source).FirstOrDefault(d => d.Id == id);
        Assert.NotNull(diag);
        Assert.Equal(expected, diag!.Severity);
    }

    /// <summary>
    /// Diagnostics a user's build actually shows: the analyzer's plus the source generator's.
    /// Use this for diagnostics owned by the generator (see <c>ForgeAnalyzer.GeneratorOwnedIds</c>).
    /// Also enforces single ownership: the same diagnostic ID must never come from both sides,
    /// or users would see it twice.
    /// </summary>
    protected static ImmutableArray<Diagnostic> GetToolchainDiagnostics(string source)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source);
        var compilation = CSharpCompilation.Create(
            assemblyName: "AnalyzerTestAssembly",
            syntaxTrees: new[] { syntaxTree },
            references: BaseReferences,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var analyzerDiagnostics = compilation
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new ForgeAnalyzer()))
            .GetAnalyzerDiagnosticsAsync(CancellationToken.None).Result
            .Where(d => d.Id.StartsWith("FKF"))
            .ToList();

        var generatorFkf = RunGenerator(compilation).Where(d => d.Id.StartsWith("FKF")).ToList();
        AssertNoOverlap(analyzerDiagnostics, generatorFkf);
        return analyzerDiagnostics.Concat(generatorFkf).ToImmutableArray();
    }

    protected static void AssertToolchainContainsDiagnostic(string source, string id) =>
        Assert.Contains(GetToolchainDiagnostics(source), d => d.Id == id);

    protected static void AssertToolchainNotContainsDiagnostic(string source, string id) =>
        Assert.DoesNotContain(GetToolchainDiagnostics(source), d => d.Id == id);

    protected static void AssertToolchainDiagnosticSeverity(string source, string id, DiagnosticSeverity expected)
    {
        var diag = GetToolchainDiagnostics(source).FirstOrDefault(d => d.Id == id);
        Assert.NotNull(diag);
        Assert.Equal(expected, diag!.Severity);
    }

    // Synchronous wrappers matching the old API names to avoid changing all test files
    protected static void VerifyNoDiagnostics(string source) => AssertNoDiagnostics(source);
    protected static void VerifyDiagnostic(string source, string expectedId) => AssertContainsDiagnostic(source, expectedId);
}
