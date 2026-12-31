using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using FreakyKit.Forge.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

/// <summary>
/// Incremental-generator caching: an edit that does not affect a forge class must not re-run code
/// generation for it. Without value equality on the pipeline output, every keystroke regenerates every
/// forge class in the IDE.
/// </summary>
public sealed class IncrementalCachingTests
{
    private const string ForgeClassesStep = "ForgeClasses";
    private const string ValidationStep = "Validation";
    private const string TypeUsageStep = "TypeUsage";

    private const string ForgeFile = """
        using FreakyKit.Forge;
        namespace TestNs
        {
            [Forge]
            public static partial class PersonForges
            {
                public static partial PersonDto ToDto(Person source);

                // FKF021 — keeps a located diagnostic in the cached output
                [ForgeMethod]
                public static partial PersonDto Broken(Person a, Person b);
            }
        }
        """;

    private const string TypesFile = """
        namespace TestNs
        {
            public class Person    { public string Name { get; set; } = ""; }
            public class PersonDto { public string Name { get; set; } = ""; }
        }
        """;

    // [ForgeMap] on a type no forge method maps: FKF527
    private const string AnnotatedFile = """
        using FreakyKit.Forge;
        namespace TestNs
        {
            public class Orphan    { [ForgeMap("Label")] public string Name { get; set; } = ""; }
            public class OrphanDto { public string Label { get; set; } = ""; }
        }
        """;

    private const string UnrelatedFile = """
        namespace TestNs
        {
            public class Unrelated { public int Value { get; set; } }
        }
        """;

    [Fact]
    public void UnrelatedEdit_ForgeOutputIsCached()
    {
        var (driver, compilation) = RunInitial();

        var edited = ReplaceTree(compilation, UnrelatedFile, UnrelatedFile.Replace("int Value", "int Value2"));
        driver = driver.RunGenerators(edited);
        var result = driver.GetRunResult().Results.Single();

        AssertAllOutputs(result.TrackedSteps[ForgeClassesStep], IncrementalStepRunReason.Unchanged, IncrementalStepRunReason.Cached);
        AssertAllOutputs(result.TrackedOutputSteps.SelectMany(kvp => kvp.Value), IncrementalStepRunReason.Cached, IncrementalStepRunReason.Unchanged);
    }

    [Fact]
    public void RerunWithoutChanges_EverythingCached()
    {
        var (driver, compilation) = RunInitial();

        driver = driver.RunGenerators(compilation);
        var result = driver.GetRunResult().Results.Single();

        AssertAllOutputs(result.TrackedSteps[ForgeClassesStep], IncrementalStepRunReason.Cached, IncrementalStepRunReason.Unchanged);
        AssertAllOutputs(result.TrackedOutputSteps.SelectMany(kvp => kvp.Value), IncrementalStepRunReason.Cached, IncrementalStepRunReason.Unchanged);
    }

    [Fact]
    public void UnrelatedEdit_CachedDiagnosticsAreStillReported()
    {
        var (driver, compilation) = RunInitial();

        var edited = ReplaceTree(compilation, UnrelatedFile, UnrelatedFile.Replace("int Value", "int Value2"));
        driver = driver.RunGenerators(edited);
        var result = driver.GetRunResult().Results.Single();

        var fkf021 = Assert.Single(result.Diagnostics, d => d.Id == "FKF021");
        Assert.True(fkf021.Location.IsInSource);
        Assert.Contains("PersonForges", fkf021.Location.SourceTree!.ToString());
    }

    [Fact]
    public void EditToMappedType_RegeneratesWithNewMember()
    {
        var (driver, compilation) = RunInitial();

        var newTypes = TypesFile.Replace(
            "public class PersonDto { public string Name { get; set; } = \"\"; }",
            "public class PersonDto { public string Name { get; set; } = \"\"; public int Age { get; set; } }")
            .Replace(
            "public class Person    { public string Name { get; set; } = \"\"; }",
            "public class Person    { public string Name { get; set; } = \"\"; public int Age { get; set; } }");
        var edited = ReplaceTree(compilation, TypesFile, newTypes);
        driver = driver.RunGenerators(edited);
        var result = driver.GetRunResult().Results.Single();

        Assert.Contains(result.TrackedSteps[ForgeClassesStep].SelectMany(s => s.Outputs),
            o => o.Reason == IncrementalStepRunReason.Modified);
        var generated = string.Join("\n", result.GeneratedSources.Select(s => s.SourceText.ToString()));
        Assert.Contains("__result.Age = source.Age", generated);
    }

    [Fact]
    public void UnrelatedEdit_AttributeChecksUseCachedTypeUsage()
    {
        // FKF527/FKF528: the forge type-usage index is rebuilt from per-class values and compares equal, so the
        // attribute checks aren't recomputed and their diagnostics are still reported
        var (driver, compilation) = RunInitial();

        var edited = ReplaceTree(compilation, UnrelatedFile, UnrelatedFile.Replace("int Value", "int Value2"));
        driver = driver.RunGenerators(edited);
        var result = driver.GetRunResult().Results.Single();

        AssertAllOutputs(result.TrackedSteps[TypeUsageStep], IncrementalStepRunReason.Unchanged, IncrementalStepRunReason.Cached);
        Assert.Single(result.Diagnostics, d => d.Id == "FKF527");
    }

    [Fact]
    public void NewForgeMethodForAnnotatedType_ClearsFKF527()
    {
        var (driver, compilation) = RunInitial();
        Assert.Single(driver.GetRunResult().Results.Single().Diagnostics, d => d.Id == "FKF527");

        var edited = ReplaceTree(compilation, ForgeFile, ForgeFile.Replace(
            "public static partial PersonDto ToDto(Person source);",
            "public static partial PersonDto ToDto(Person source);\n        public static partial OrphanDto ToOrphan(Orphan source);"));
        driver = driver.RunGenerators(edited);
        var result = driver.GetRunResult().Results.Single();

        Assert.Contains(result.TrackedSteps[TypeUsageStep].SelectMany(s => s.Outputs), o => o.Reason == IncrementalStepRunReason.Modified);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF527");
    }

    [Fact]
    public void PipelineValues_DoNotHoldCompilationOrSymbols()
    {
        var (driver, _) = RunInitial();
        var result = driver.GetRunResult().Results.Single();

        foreach (var step in result.TrackedSteps
                     .Where(kvp => kvp.Key == ForgeClassesStep || kvp.Key == ValidationStep || kvp.Key == TypeUsageStep)
                     .SelectMany(kvp => kvp.Value))
        {
            foreach (var (value, _) in step.Outputs)
                AssertNoBannedTypes(value, new HashSet<object>(ReferenceEqualityComparer.Instance), path: step.Name ?? "step");
        }
    }

    // ─── Helpers ───────────────────────────────────────────────────────────────

    private static (GeneratorDriver Driver, Compilation Compilation) RunInitial()
    {
        var compilation = CSharpCompilation.Create(
            "CachingTests",
            new[]
            {
                CSharpSyntaxTree.ParseText(ForgeFile, path: "PersonForges.cs"),
                CSharpSyntaxTree.ParseText(TypesFile, path: "Types.cs"),
                CSharpSyntaxTree.ParseText(UnrelatedFile, path: "Unrelated.cs"),
                CSharpSyntaxTree.ParseText(AnnotatedFile, path: "Annotated.cs"),
            },
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new[] { new ForgeGenerator().AsSourceGenerator() },
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGenerators(compilation);
        return (driver, compilation);
    }

    private static Compilation ReplaceTree(Compilation compilation, string oldText, string newText)
    {
        var oldTree = compilation.SyntaxTrees.Single(t => t.ToString() == oldText);
        var newTree = oldTree.WithChangedText(Microsoft.CodeAnalysis.Text.SourceText.From(newText));
        return compilation.ReplaceSyntaxTree(oldTree, newTree);
    }

    private static void AssertAllOutputs(IEnumerable<IncrementalGeneratorRunStep> steps, params IncrementalStepRunReason[] allowed)
    {
        var outputs = steps.SelectMany(s => s.Outputs).ToList();
        Assert.NotEmpty(outputs);
        foreach (var (_, reason) in outputs)
            Assert.Contains(reason, allowed);
    }

    private static readonly Type[] BannedTypes =
    {
        typeof(Compilation), typeof(ISymbol), typeof(SemanticModel), typeof(SyntaxNode),
    };

    private static void AssertNoBannedTypes(object? value, HashSet<object> visited, string path)
    {
        if (value is null || value is string || value.GetType().IsPrimitive || value.GetType().IsEnum) return;
        if (!visited.Add(value)) return;

        var type = value.GetType();
        foreach (var banned in BannedTypes)
            Assert.False(banned.IsAssignableFrom(type), $"Pipeline value at '{path}' holds a {banned.Name} ({type.FullName}); it would root the compilation and break caching.");

        // DiagnosticDescriptor is static metadata; SyntaxTree is intentionally kept (see DiagnosticInfo)
        if (value is DiagnosticDescriptor || value is SyntaxTree) return;

        if (value is IEnumerable enumerable)
        {
            int i = 0;
            foreach (var item in enumerable)
                AssertNoBannedTypes(item, visited, $"{path}[{i++}]");
            return;
        }

        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            AssertNoBannedTypes(field.GetValue(value), visited, $"{path}.{field.Name}");
    }

    private static readonly IReadOnlyList<MetadataReference> References = BuildReferences();

    private static IReadOnlyList<MetadataReference> BuildReferences()
    {
        var runtimePath = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(ForgeAttribute).Assembly.Location),
        };
        foreach (var name in new[] { "System.Runtime.dll", "netstandard.dll", "System.Collections.dll" })
        {
            var path = Path.Combine(runtimePath, name);
            if (File.Exists(path)) refs.Add(MetadataReference.CreateFromFile(path));
        }
        return refs;
    }
}
