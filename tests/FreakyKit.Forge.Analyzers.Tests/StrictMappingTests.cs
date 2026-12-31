using Microsoft.CodeAnalysis;
using Xunit;

namespace FreakyKit.Forge.Analyzers.Tests;

public sealed class StrictMappingTests : AnalyzerTestBase
{
    [Fact]
    public void FKF110_StrictMapping_UnmappedDestMember_EmitsError()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; public int Age { get; set; } }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(StrictMapping = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;
        AssertContainsDiagnostic(source, "FKF110");
        AssertDiagnosticSeverity(source, "FKF110", DiagnosticSeverity.Error);
    }

    [Fact]
    public void FKF111_StrictMapping_UnusedSourceMember_EmitsError()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; public int Age { get; set; } }
                public class Dest   { public string Name { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(StrictMapping = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;
        AssertContainsDiagnostic(source, "FKF111");
        AssertDiagnosticSeverity(source, "FKF111", DiagnosticSeverity.Error);
    }

    [Fact]
    public void StrictMapping_PerfectMatch_NoDriftErrors()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; public int Age { get; set; } }
                public class Dest   { public string Name { get; set; } = ""; public int Age { get; set; } }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(StrictMapping = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;
        AssertNotContainsDiagnostic(source, "FKF110");
        AssertNotContainsDiagnostic(source, "FKF111");
    }

    [Fact]
    public void StrictMapping_Off_UnmappedDestMember_EmitsWarningNotError()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; public int Age { get; set; } }

                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """;
        // FKF100 (warning) should be emitted, not FKF110 (error)
        AssertContainsDiagnostic(source, "FKF100");
        AssertNotContainsDiagnostic(source, "FKF110");
    }

    [Fact]
    public void StrictMapping_Off_UnusedSourceMember_EmitsWarningNotError()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; public int Age { get; set; } }
                public class Dest   { public string Name { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """;
        // FKF101 (warning) should be emitted, not FKF111 (error)
        AssertContainsDiagnostic(source, "FKF101");
        AssertNotContainsDiagnostic(source, "FKF111");
    }

    [Fact]
    public void StrictMapping_IgnoredMember_DoesNotTriggerDrift()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; [ForgeIgnore] public int InternalId { get; set; } }
                public class Dest   { public string Name { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(StrictMapping = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;
        AssertNotContainsDiagnostic(source, "FKF111");
    }

    [Fact]
    public void StrictMapping_BothDrift_EmitsBothErrors()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; public int Extra { get; set; } }
                public class Dest   { public string Name { get; set; } = ""; public int Missing { get; set; } }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(StrictMapping = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;
        AssertContainsDiagnostic(source, "FKF110");
        AssertContainsDiagnostic(source, "FKF111");
    }

    // ─── FKF114: read-only name matches under strict mode ─────────────────────

    private static string ReadOnlySource(string dest, string method, bool strict = true) => $$"""
        using FreakyKit.Forge;
        namespace TestNs
        {
            public class Source { public string Name { get; set; } = ""; public int Age { get; set; } }
            {{dest}}
            [Forge]
            public static partial class MyForges
            {
                [ForgeMethod(StrictMapping = {{(strict ? "true" : "false")}})]
                {{method}}
            }
        }
        """;

    [Fact]
    public void FKF114_StrictMapping_GetOnlyDestMember_EmitsError()
    {
        var source = ReadOnlySource(
            "public class Dest { public string Name { get; } = \"\"; public int Age { get; set; } }",
            "public static partial Dest ToDest(Source source);");
        AssertDiagnosticSeverity(source, "FKF114", DiagnosticSeverity.Error);
        AssertNotContainsDiagnostic(source, "FKF107");
    }

    [Fact]
    public void FKF114_StrictMapping_InitOnlyInUpdate_EmitsError()
    {
        var source = ReadOnlySource(
            "public class Dest { public string Name { get; init; } = \"\"; public int Age { get; set; } }",
            "public static partial void Update(Source source, Dest dest);");
        AssertDiagnosticSeverity(source, "FKF114", DiagnosticSeverity.Error);
    }

    [Fact]
    public void FKF114_NotReported_WhenReadOnlyMemberIgnored()
    {
        var source = ReadOnlySource(
            "public class Dest { [ForgeIgnore] public string Name { get; } = \"\"; public int Age { get; set; } }",
            "public static partial Dest ToDest(Source source);");
        AssertNotContainsDiagnostic(source, "FKF114");
    }

    [Fact]
    public void FKF114_NotReported_WhenConstructorSetsMember()
    {
        var source = ReadOnlySource(
            "public class Dest { public Dest(string name) { Name = name; } public string Name { get; } public int Age { get; set; } }",
            "public static partial Dest ToDest(Source source);");
        AssertNotContainsDiagnostic(source, "FKF114");
        AssertNotContainsDiagnostic(source, "FKF107");
    }

    [Fact]
    public void FKF107_NotStrict_ReadOnlyMatchStaysInfo()
    {
        var source = ReadOnlySource(
            "public class Dest { public string Name { get; } = \"\"; public int Age { get; set; } }",
            "public static partial Dest ToDest(Source source);", strict: false);
        AssertDiagnosticSeverity(source, "FKF107", DiagnosticSeverity.Info);
        AssertNotContainsDiagnostic(source, "FKF114");
    }

    [Fact]
    public void FKF114_NotReported_WhenConstructorSetsForgeMapRenamedMember()
    {
        // Title's key is "name" ([ForgeMap]); the constructor parameter sets it by its declared name
        var source = ReadOnlySource(
            "public class Dest { public Dest([ForgeMap(\"Name\")] string title) { Title = title; } [ForgeMap(\"Name\")] public string Title { get; } public int Age { get; set; } }",
            "public static partial Dest ToDest(Source source);");
        AssertNotContainsDiagnostic(source, "FKF114");
        AssertNotContainsDiagnostic(source, "FKF107");
        AssertNotContainsDiagnostic(source, "FKF111");
        AssertToolchainNotContainsDiagnostic(source, "FKF200");
    }

    [Theory]
    [InlineData("List<Dest> ToDests(List<Source> source)")]
    [InlineData("Dest[] ToDests(Source[] source)")]
    [InlineData("Dictionary<string, Dest> ToDests(Dictionary<string, Source> source)")]
    public void StrictProjection_CollectionTypesOwnMembers_NotReported(string signature)
    {
        // A projection maps elements / values; List<T>.Count, Dictionary<K,V>.Count and the like are never mapped
        var source = $$"""
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                    [ForgeMethod(StrictMapping = true)]
                    public static partial {{signature}};
                }
            }
            """;
        foreach (var id in new[] { "FKF107", "FKF110", "FKF111", "FKF114", "FKF100", "FKF101" })
            AssertToolchainNotContainsDiagnostic(source, id);
    }
}
