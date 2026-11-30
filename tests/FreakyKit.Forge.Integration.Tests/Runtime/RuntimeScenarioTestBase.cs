using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using FreakyKit.Forge.Analyzers;
using FreakyKit.Forge.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// Compiles a source snippet with the Forge generator, loads the result, and runs it.
/// <para>
/// Each scenario source declares its types and forge classes like user code, plus a
/// <c>public static class Scenario { public static string Run() { ... } }</c> that uses the generated
/// mappers and returns a string describing the result. Tests assert on that string, so they verify what
/// the generated code <em>does</em>, not what it looks like.
/// </para>
/// <para>
/// A scenario fails if the toolchain reports any error a real build would fail on: generator errors,
/// analyzer errors, or compiler errors in the generated code.
/// </para>
/// </summary>
public abstract class RuntimeScenarioTestBase
{
    private static readonly IReadOnlyList<MetadataReference> References = BuildReferences();

    private static IReadOnlyList<MetadataReference> BuildReferences()
    {
        // Every assembly of the running .NET runtime, so scenarios can use any BCL type.
        var tpa = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p).StartsWith("System.") || Path.GetFileName(p) is "netstandard.dll" or "mscorlib.dll");

        return tpa
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .Append(MetadataReference.CreateFromFile(typeof(ForgeAttribute).Assembly.Location))
            .ToList();
    }

    /// <summary>Generates, compiles, loads, and runs <c>Scenario.Run()</c>; returns its result.</summary>
    protected static string RunScenario(string source)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName: "Scenario_" + Guid.NewGuid().ToString("N"),
            syntaxTrees: new[] { CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest)) },
            references: References,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var driver = CSharpGeneratorDriver
            .Create(new ForgeGenerator().AsSourceGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generatorDiagnostics);
        var generated = string.Join("\n\n// ─── next file ───\n\n",
            driver.GetRunResult().GeneratedTrees.Select(t => t.ToString()));

        var analyzerDiagnostics = output
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new ForgeAnalyzer()))
            .GetAnalyzerDiagnosticsAsync().Result;

        var errors = generatorDiagnostics
            .Concat(analyzerDiagnostics)
            .Concat(output.GetDiagnostics())
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();
        if (errors.Count > 0)
            Assert.Fail("Scenario did not build:\n" + string.Join("\n", errors) + "\n\nGenerated:\n" + generated);

        using var stream = new MemoryStream();
        var emit = output.Emit(stream);
        if (!emit.Success)
            Assert.Fail("Emit failed:\n" + string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) + "\n\nGenerated:\n" + generated);
        stream.Position = 0;

        var context = new AssemblyLoadContext("ForgeScenario", isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(stream);
            var scenario = assembly.GetTypes().SingleOrDefault(t => t.Name == "Scenario")
                ?? throw new InvalidOperationException("Scenario source must declare a 'Scenario' class.");
            var run = scenario.GetMethod("Run", BindingFlags.Public | BindingFlags.Static)
                ?? throw new InvalidOperationException("Scenario must declare 'public static string Run()'.");
            try
            {
                return (string)run.Invoke(null, null)!;
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                Assert.Fail($"Scenario threw {ex.InnerException.GetType().Name}: {ex.InnerException.Message}\n\nGenerated:\n{generated}");
                throw;
            }
        }
        finally
        {
            context.Unload();
        }
    }
}
