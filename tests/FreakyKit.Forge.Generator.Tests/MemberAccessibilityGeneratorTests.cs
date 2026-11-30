using System.Linq;
using Microsoft.CodeAnalysis;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

/// <summary>
/// FKF113: a member with a same-named counterpart is skipped because the member itself is not
/// accessible from the generated code. Inaccessible getters/setters are the analyzer's FKF108/FKF107.
/// </summary>
public sealed class MemberAccessibilityGeneratorTests : GeneratorTestBase
{
    private static string Source(string sourceType, string destType) => $$"""
        using FreakyKit.Forge;

        namespace TestNs
        {
            {{sourceType}}
            {{destType}}

            [Forge]
            public static partial class Forges
            {
                public static partial Dest ToDest(Source source);
            }
        }
        """;

    [Fact]
    public void FKF113_SourcePrivateProperty_EmitsInfo()
    {
        var result = RunGenerator(Source(
            "public class Source { private string Name { get; set; } = \"\"; public int Age { get; set; } }",
            "public class Dest { public string Name { get; set; } = \"\"; public int Age { get; set; } }"));

        AssertNoErrors(result);
        var diag = Assert.Single(result.Diagnostics, d => d.Id == "FKF113");
        Assert.Equal(DiagnosticSeverity.Info, diag.Severity);
        Assert.Contains("'Name' on 'Source' is private", diag.GetMessage());
        Assert.DoesNotContain("__result.Name", AssertSingleGeneratedFile(result));
    }

    [Fact]
    public void FKF113_DestinationProtectedProperty_EmitsInfo()
    {
        var result = RunGenerator(Source(
            "public class Source { public string Name { get; set; } = \"\"; public int Age { get; set; } }",
            "public class Dest { protected string Name { get; set; } = \"\"; public int Age { get; set; } }"));

        var diag = Assert.Single(result.Diagnostics, d => d.Id == "FKF113");
        Assert.Contains("'Name' on 'Dest' is protected", diag.GetMessage());
    }

    [Fact]
    public void FKF113_InheritedPrivateProtectedSourceMember_EmitsInfo()
    {
        var result = RunGenerator(Source(
            "public class SourceBase { private protected string Name { get; set; } = \"\"; } public class Source : SourceBase { public int Age { get; set; } }",
            "public class Dest { public string Name { get; set; } = \"\"; public int Age { get; set; } }"));

        var diag = Assert.Single(result.Diagnostics, d => d.Id == "FKF113");
        Assert.Contains("is private protected", diag.GetMessage());
    }

    [Fact]
    public void FKF113_NotEmitted_WhenNoCounterpartExists()
    {
        var result = RunGenerator(Source(
            "public class Source { public string Name { get; set; } = \"\"; private int Secret { get; set; } }",
            "public class Dest { public string Name { get; set; } = \"\"; protected int Total { get; set; } }"));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF113");
    }

    [Fact]
    public void FKF113_NotEmitted_WhenConstructorProvidesMember()
    {
        var result = RunGenerator(Source(
            "public class Source { public string Name { get; set; } = \"\"; }",
            "public class Dest { public Dest(string name) { Name = name; } private string Name { get; set; } }"));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF113");
        Assert.Contains("new Dest(source.Name)", AssertSingleGeneratedFile(result));
    }

    [Fact]
    public void FKF113_NotEmitted_WhenMemberIsForgeIgnored()
    {
        var result = RunGenerator(Source(
            "public class Source { public string Name { get; set; } = \"\"; public int Age { get; set; } }",
            "public class Dest { [ForgeIgnore] protected string Name { get; set; } = \"\"; public int Age { get; set; } }"));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF113");
    }

    [Fact]
    public void FKF113_NotEmitted_ForPrivateSetter_WhichIsAnalyzerFKF107()
    {
        // The member is public; only its setter is private. The analyzer reports FKF107.
        var result = RunGenerator(Source(
            "public class Source { public string Name { get; set; } = \"\"; public int Age { get; set; } }",
            "public class Dest { public string Name { get; private set; } = \"\"; public int Age { get; set; } }"));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF113");
        Assert.DoesNotContain("__result.Name", AssertSingleGeneratedFile(result));
    }

    [Fact]
    public void FKF113_NotEmitted_ForProtectedGetter_WhichIsAnalyzerFKF108()
    {
        var result = RunGenerator(Source(
            "public class Source { public string Name { protected get; set; } = \"\"; public int Age { get; set; } }",
            "public class Dest { public string Name { get; set; } = \"\"; public int Age { get; set; } }"));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF113");
    }
}
