using System.Linq;
using Microsoft.CodeAnalysis;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

/// <summary>
/// FKF021 ([ForgeMethod] on an invalid method shape) and FKF204 (unsupported source/destination type).
/// Both cover cases the generator previously skipped without any diagnostic.
/// </summary>
public sealed class MethodShapeGeneratorTests : GeneratorTestBase
{
    private const string Types = """
                public class Source { public string Name { get; set; } = ""; }
                public class Dest { public string Name { get; set; } = ""; }
        """;

    private static string Wrap(string forgeBody, string forgeAttr = "[Forge]") => $$"""
        using FreakyKit.Forge;

        namespace TestNs
        {
        {{Types}}

            {{forgeAttr}}
            public static partial class Forges
            {
        {{forgeBody}}
            }
        }
        """;

    private static Diagnostic SingleDiagnostic(ForgeRunResult result, string id)
        => Assert.Single(result.Diagnostics, d => d.Id == id);

    // ─── FKF021 ───────────────────────────────────────────────────────────────

    [Fact]
    public void FKF021_GenericForgeMethodWithNonMapperParameter_EmitsWarning()
    {
        var result = RunGenerator(Wrap("""
                    [ForgeMethod]
                    public static partial Dest ToDest<T>(Source source, T extra);
            """));

        var diag = SingleDiagnostic(result, "FKF021");
        Assert.Equal(DiagnosticSeverity.Warning, diag.Severity);
        Assert.Contains("'ToDest'", diag.GetMessage());
        Assert.Contains("parameter 'extra'", diag.GetMessage());
        Assert.Contains("Func<TIn, TOut> mappers", diag.GetMessage());
    }

    [Fact]
    public void FKF021_GenericUpdateMethodWithNonMapperParameter_EmitsWarning()
    {
        var result = RunGenerator(Wrap("""
                    [ForgeMethod]
                    public static partial void Apply<T>(Source source, Dest dest, T extra);
            """));

        var diag = SingleDiagnostic(result, "FKF021");
        Assert.Contains("parameter 'extra'", diag.GetMessage());
        Assert.Contains("after the destination", diag.GetMessage());
    }

    [Fact]
    public void FKF021_GenericVoidMethodWithOneParameter_EmitsWarning()
    {
        var result = RunGenerator(Wrap("""
                    [ForgeMethod]
                    public static partial void Apply<T>(Source source);
            """));

        var diag = SingleDiagnostic(result, "FKF021");
        Assert.Contains("generic update methods need the source and the destination", diag.GetMessage());
    }

    [Fact]
    public void FKF021_CreateShapeWithTwoParameters_EmitsWarning()
    {
        var result = RunGenerator(Wrap("""
                    [ForgeMethod]
                    public static partial Dest ToDest(Source source, Source other);
            """));

        var diag = SingleDiagnostic(result, "FKF021");
        Assert.Contains("returns a value and has 2 parameter(s)", diag.GetMessage());
    }

    [Fact]
    public void FKF021_VoidWithOneParameter_EmitsWarning()
    {
        var result = RunGenerator(Wrap("""
                    [ForgeMethod]
                    public static partial void Touch(Source source);
            """));

        var diag = SingleDiagnostic(result, "FKF021");
        Assert.Contains("returns void and has 1 parameter(s)", diag.GetMessage());
    }

    [Fact]
    public void FKF021_NonPartialMethodWithBody_EmitsWarning()
    {
        var result = RunGenerator(Wrap("""
                    [ForgeMethod]
                    public static Dest ToDest(Source source) => new Dest();
            """));

        var diag = SingleDiagnostic(result, "FKF021");
        Assert.Contains("is not declared partial", diag.GetMessage());
    }

    [Fact]
    public void FKF021_ExplicitMode_InvalidShape_EmitsWarning()
    {
        var result = RunGenerator(Wrap("""
                    [ForgeMethod]
                    public static partial Dest ToDest(Source source);

                    [ForgeMethod]
                    public static partial Dest Broken(Source a, Source b);
            """, "[Forge(Mode = ForgeMode.Explicit)]"));

        var diag = SingleDiagnostic(result, "FKF021");
        Assert.Contains("'Broken'", diag.GetMessage());
        // The valid method is still generated
        Assert.Contains("ToDest(", AssertSingleGeneratedFile(result));
    }

    [Fact]
    public void FKF021_NotEmitted_ForValidForgeMethod()
    {
        var result = RunGenerator(Wrap("""
                    [ForgeMethod]
                    public static partial Dest ToDest(Source source);
            """));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF021");
    }

    [Fact]
    public void FKF021_NotEmitted_ForUnattributedHelperMethod()
    {
        var result = RunGenerator(Wrap("""
                    public static partial Dest ToDest(Source source);

                    public static int Helper(Source a, Source b) => 0;
            """));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF021");
    }

    [Fact]
    public void FKF021_NotEmitted_ForPartialImplementationWithBody()
    {
        // A bodied partial is FKF020's territory (reported by the analyzer), not FKF021
        var result = RunGenerator(Wrap("""
                    [ForgeMethod]
                    public static partial Dest ToDest(Source source) { return new Dest(); }
            """));

        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF021");
    }

    // ─── FKF204 ───────────────────────────────────────────────────────────────

    [Fact]
    public void FKF204_ArraySourceToObject_EmitsError()
    {
        var result = RunGenerator(Wrap("""
                    public static partial Dest ToDest(int[] source);
            """));

        var diag = SingleDiagnostic(result, "FKF204");
        Assert.Equal(DiagnosticSeverity.Error, diag.Severity);
        Assert.Contains("source type 'int[]'", diag.GetMessage());
        AssertNoGeneratedSource(result);
    }

    [Fact]
    public void FKF204_ObjectToArrayDestination_EmitsError()
    {
        var result = RunGenerator(Wrap("""
                    public static partial int[] ToArray(Source source);
            """));

        var diag = SingleDiagnostic(result, "FKF204");
        Assert.Contains("destination type 'int[]'", diag.GetMessage());
        AssertNoGeneratedSource(result);
    }

    [Fact]
    public void FKF204_UpdateMethodWithArrayDestination_EmitsError()
    {
        var result = RunGenerator(Wrap("""
                    public static partial void Apply(Source source, int[] target);
            """));

        var diag = SingleDiagnostic(result, "FKF204");
        Assert.Contains("destination type 'int[]'", diag.GetMessage());
    }

    [Fact]
    public void FKF204_NotEmitted_ForArrayToArrayProjection()
    {
        var result = RunGenerator(Wrap("""
                    public static partial Dest ToDest(Source source);
                    public static partial Dest[] ToDestArray(Source[] source);
            """));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF204");
    }
}
