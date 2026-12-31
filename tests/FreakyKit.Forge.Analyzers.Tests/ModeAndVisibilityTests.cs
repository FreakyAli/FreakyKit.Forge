using Microsoft.CodeAnalysis;
using Xunit;

namespace FreakyKit.Forge.Analyzers.Tests;

/// <summary>
/// Tests for FKF001, FKF002, FKF010, FKF011 — Mode and Visibility diagnostics.
/// </summary>
public sealed class ModeAndVisibilityTests : AnalyzerTestBase
{
    // ─── Hooks are not forge methods ─────────────────────────────────────────

    [Theory]
    [InlineData("Implicit")]
    [InlineData("Explicit")]
    public void Hooks_DeclaredWithoutBody_NoFKF002OrFKF010(string mode)
    {
        // A declaration-only hook (private by default) has the update shape; a generic OnAfter hook has the generic
        // update shape. The generator skips both before its explicit-mode and private filters.
        var source = $$"""
            using System;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; }
                public class Box<T> { public T Value { get; set; } = default!; }

                [Forge(Mode = ForgeMode.{{mode}})]
                public static partial class MyForges
                {
                    [ForgeMethod]
                    public static partial Dest ToDest(Source source);
                    static partial void OnAfterToDest(Source source, Dest result);

                    [ForgeMethod]
                    public static partial Box<TOut> ToBox<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map);
                    static partial void OnAfterToBox<TIn, TOut>(Box<TIn> source, Box<TOut> result);
                }
            }
            """;

        AssertNotContainsDiagnostic(source, "FKF002");
        AssertNotContainsDiagnostic(source, "FKF010");
    }

    // ─── FKF001: Explicit mode activated ─────────────────────────────────────

    [Fact]
    public void FKF001_ExplicitMode_EmitsInfo()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; }

                [Forge(Mode = ForgeMode.Explicit)]
                public static partial class MyForges
                {
                    [ForgeMethod]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        AssertContainsDiagnostic(source, "FKF001");
        AssertDiagnosticSeverity(source, "FKF001", DiagnosticSeverity.Info);
    }

    [Fact]
    public void FKF001_ImplicitMode_NoInfo() =>
        AssertNotContainsDiagnostic("""
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """, "FKF001");

    // ─── FKF002: Method ignored in explicit mode ──────────────────────────────

    [Fact]
    public void FKF002_ExplicitMode_UnmarkedMethodGetsWarning()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; }
                [Forge(Mode = ForgeMode.Explicit)]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """;
        AssertContainsDiagnostic(source, "FKF002");
        AssertDiagnosticSeverity(source, "FKF002", DiagnosticSeverity.Warning);
    }

    [Fact]
    public void FKF002_ExplicitMode_MarkedMethodNoWarning() =>
        AssertNotContainsDiagnostic("""
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; }
                [Forge(Mode = ForgeMode.Explicit)]
                public static partial class MyForges
                {
                    [ForgeMethod]
                    public static partial Dest ToDest(Source source);
                }
            }
            """, "FKF002");

    [Fact]
    public void FKF002_ImplicitMode_NoWarning() =>
        AssertNotContainsDiagnostic("""
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """, "FKF002");

    // ─── FKF010: Private method ignored ──────────────────────────────────────

    [Fact]
    public void FKF010_PrivateMethod_EmitsWarning()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class MyForges
                {
                    private static partial Dest ToDest(Source source);
                }
            }
            """;
        AssertContainsDiagnostic(source, "FKF010");
        AssertDiagnosticSeverity(source, "FKF010", DiagnosticSeverity.Warning);
    }

    [Fact]
    public void FKF010_PublicMethod_NoWarning() =>
        AssertNotContainsDiagnostic("""
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """, "FKF010");

    [Fact]
    public void FKF010_InternalMethod_NoWarning() =>
        AssertNotContainsDiagnostic("""
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class MyForges
                {
                    internal static partial Dest ToDest(Source source);
                }
            }
            """, "FKF010");

    // ─── FKF011: Private visibility enabled ──────────────────────────────────

    [Fact]
    public void FKF011_ShouldIncludePrivate_EmitsInfo()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; }
                [Forge(ShouldIncludePrivate = true)]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """;
        AssertContainsDiagnostic(source, "FKF011");
        AssertDiagnosticSeverity(source, "FKF011", DiagnosticSeverity.Info);
    }

    [Fact]
    public void FKF011_DefaultConfig_NoInfo() =>
        AssertNotContainsDiagnostic("""
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """, "FKF011");
}
