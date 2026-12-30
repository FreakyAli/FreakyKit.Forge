using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using FreakyKit.Forge.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace FreakyKit.Forge.Analyzers.Tests;

/// <summary>
/// Forge-shaped partial declarations with a hand-written implementation part: FKF022 (Info) in implicit mode,
/// FKF020 (Error, on the body) with [ForgeMethod]. The generator skips them, so there's no CS0757.
/// </summary>
public sealed class HandWrittenImplementationAnalyzerTests : AnalyzerTestBase
{
    private const string ImplicitHandWritten = """
        using FreakyKit.Forge;
        namespace TestNs
        {
            public class Src { public string Name { get; set; } = ""; public int Extra { get; set; } }
            public class Dst { public string Name { get; set; } = ""; public int Missing { get; set; } }
            [Forge] public static partial class F
            {
                public static partial Dst To(Src source);
                public static partial Dst To(Src source) => new Dst { Name = source.Name };
                public static partial Src Back(Dst source);
            }
        }
        """;

    [Fact]
    public void ImplicitMode_HandWritten_FKF022Info()
    {
        AssertToolchainDiagnosticSeverity(ImplicitHandWritten, "FKF022", DiagnosticSeverity.Info);
        AssertToolchainNotContainsDiagnostic(ImplicitHandWritten, "FKF020");
        var fkf022 = GetToolchainDiagnostics(ImplicitHandWritten).Where(d => d.Id == "FKF022").ToList();
        Assert.Single(fkf022);
        Assert.Contains("'To'", fkf022[0].GetMessage());
    }

    [Fact]
    public void ImplicitMode_HandWritten_NoMemberDiagnostics()
    {
        // Src.Extra / Dst.Missing would be FKF101 / FKF100 for a generated To; the hand-written one isn't analyzed.
        // Back (generated) still is: Dst.Missing has no counterpart on Src → FKF101 for Back only.
        var diags = GetToolchainDiagnostics(ImplicitHandWritten);
        Assert.DoesNotContain(diags, d => d.Id == "FKF100" && d.GetMessage().Contains("Missing"));
    }

    [Fact]
    public void ForgeMethodAttribute_HandWritten_FKF020OnBody()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; }
                public class Dst { public string Name { get; set; } = ""; }
                [Forge] public static partial class F
                {
                    [ForgeMethod] public static partial Dst To(Src source);
                    public static partial Dst To(Src source) => new Dst { Name = source.Name };
                }
            }
            """;
        AssertToolchainDiagnosticSeverity(source, "FKF020", DiagnosticSeverity.Error);
        AssertToolchainNotContainsDiagnostic(source, "FKF022");
        var fkf020 = GetToolchainDiagnostics(source).Single(d => d.Id == "FKF020");
        var line = fkf020.Location.GetLineSpan().StartLinePosition.Line;
        Assert.Contains("=> new Dst", source.Split('\n')[line]);
    }

    [Fact]
    public void ExplicitMode_ForgeMethodWithHandWrittenImplementation_FKF020()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; }
                public class Dst { public string Name { get; set; } = ""; }
                [Forge(Mode = ForgeMode.Explicit)] public static partial class F
                {
                    [ForgeMethod] public static partial Dst To(Src source);
                    public static partial Dst To(Src source) => new Dst { Name = source.Name };
                }
            }
            """;
        AssertToolchainContainsDiagnostic(source, "FKF020");
    }

    [Fact]
    public void ExplicitMode_HandWrittenWithoutForgeMethod_NoDiagnostic()
    {
        // Not a forge method in explicit mode, and implemented: neither FKF002 ("ignored") nor FKF022
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; }
                public class Dst { public string Name { get; set; } = ""; }
                [Forge(Mode = ForgeMode.Explicit)] public static partial class F
                {
                    [ForgeMethod] public static partial Dst To(Src source);
                    public static partial Src Back(Dst source);
                    public static partial Src Back(Dst source) => new Src { Name = source.Name };
                }
            }
            """;
        AssertToolchainNotContainsDiagnostic(source, "FKF002");
        AssertToolchainNotContainsDiagnostic(source, "FKF022");
        AssertToolchainNotContainsDiagnostic(source, "FKF020");
    }

    [Fact]
    public void PrivateHandWritten_FKF022NotFKF010()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; }
                public class Dst { public string Name { get; set; } = ""; }
                [Forge] public static partial class F
                {
                    public static partial Dst To(Src source);
                    private static partial Src Back(Dst source);
                    private static partial Src Back(Dst source) => new Src { Name = source.Name };
                }
            }
            """;
        AssertToolchainContainsDiagnostic(source, "FKF022");
        AssertToolchainNotContainsDiagnostic(source, "FKF010");
    }

    [Fact]
    public void HandWrittenHook_NoFKF022()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; }
                public class Dst { public string Name { get; set; } = ""; }
                [Forge] public static partial class F
                {
                    public static partial Dst To(Src source);
                    static partial void OnAfterTo(Src source, Dst result);
                    static partial void OnAfterTo(Src source, Dst result) => result.Name += "!";
                }
            }
            """;
        AssertToolchainNotContainsDiagnostic(source, "FKF022");
        AssertToolchainNotContainsDiagnostic(source, "FKF010");
    }

    [Fact]
    public void RealBuild_GeneratedImplementationsDontCount()
    {
        // In a real build the analyzer sees the generator's output: generated bodies (*.g.cs) are not hand-written,
        // so a generated method gets neither FKF020 nor FKF022, and the hand-written one still gets FKF022.
        var compilation = CSharpCompilation.Create(
            "RealBuildAssembly",
            new[] { CSharpSyntaxTree.ParseText(ImplicitHandWritten) },
            BaseReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new ForgeGenerator().AsSourceGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var withGenerated, out _);
        Assert.Contains(withGenerated.SyntaxTrees, t => t.FilePath.EndsWith(".g.cs"));
        // No second body for the hand-written method (the test references lack some assemblies the generated
        // usings name, so only the errors that matter here are checked)
        Assert.DoesNotContain(withGenerated.GetDiagnostics(), d => d.Id is "CS0757" or "CS0111" or "CS0121");

        var diags = withGenerated
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new ForgeAnalyzer()))
            .GetAnalyzerDiagnosticsAsync(CancellationToken.None).Result;
        Assert.DoesNotContain(diags, d => d.Id == "FKF020");
        var fkf022 = diags.Where(d => d.Id == "FKF022").ToList();
        Assert.Single(fkf022);
        Assert.Contains("'To'", fkf022[0].GetMessage());
    }
}
