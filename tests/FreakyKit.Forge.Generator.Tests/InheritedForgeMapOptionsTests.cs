using System.Linq;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

/// <summary>
/// Per-member <c>[ForgeMap]</c> options (IgnoreIfNull, IgnoreIfDefault, DefaultValue, ShareReference,
/// Condition) apply when the attributed member is declared on a base type of the source or destination.
/// Member collection hands the generator the member's own symbol, wherever it is declared.
/// </summary>
public sealed class InheritedForgeMapOptionsTests : GeneratorTestBase
{
    [Fact]
    public void IgnoreIfNull_OnInheritedSourceMember_WrapsAssignment()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class SourceBase { [ForgeMap("Name", IgnoreIfNull = ForgePolicy.True)] public string? Name { get; set; } }
                public class Source : SourceBase { public string? Email { get; set; } }
                public class Dest { public string Name { get; set; } = ""; public string Email { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("if (source.Name != null) __result.Name = source.Name;", generated);
        Assert.DoesNotContain("if (source.Email != null)", generated);
    }

    [Fact]
    public void IgnoreIfNull_OnInheritedDestMember_WrapsAssignment()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string? Name { get; set; } public string? Email { get; set; } }
                public class DestBase { [ForgeMap("Name", IgnoreIfNull = ForgePolicy.True)] public string Name { get; set; } = ""; }
                public class Dest : DestBase { public string Email { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    public static partial void Update(Source source, Dest dest);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("if (source.Name != null) dest.Name = source.Name;", generated);
        Assert.DoesNotContain("if (source.Email != null)", generated);
    }

    [Fact]
    public void IgnoreIfDefault_OnInheritedDestMember_WrapsAssignment()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class DestBase { [ForgeMap("Name", IgnoreIfDefault = true)] public string Name { get; set; } = ""; }
                public class Dest : DestBase { }

                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDto(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("if (!EqualityComparer<string>.Default.Equals(source.Name, default)) __result.Name = source.Name;", generated);
    }

    [Fact]
    public void DefaultValue_OnInheritedSourceMember_UsedAsFallback()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class SourceBase { [ForgeMap("Age", DefaultValue = 0)] public int? Age { get; set; } }
                public class Source : SourceBase { }
                public class Dest { public int Age { get; set; } }

                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("source.Age ?? 0", generated);
        Assert.DoesNotContain("source.Age.Value", generated);
    }

    [Fact]
    public void ShareReference_OnInheritedDestMember_SharesReference()
    {
        const string source = """
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public List<int> A { get; set; } = new(); public List<int> B { get; set; } = new(); }
                public class DestBase
                {
                    [ForgeMap("B", ShareReference = ForgePolicy.True)]
                    public List<int> B { get; set; } = new();
                }
                public class Dest : DestBase { public List<int> A { get; set; } = new(); }

                [Forge]
                public static partial class F
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.A = source.A != null ? new List<int>(source.A) : null", generated);
        Assert.Contains("__result.B = source.B;", generated);
        Assert.Equal(1, result.Diagnostics.Count(d => d.Id == "FKF311"));
    }

    [Fact]
    public void Condition_OnInheritedDestMember_GuardsAssignment()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public int Value { get; set; } }
                public class DestBase
                {
                    [ForgeMap("Value", Condition = "IsPositive")]
                    public int Value { get; set; }
                }
                public class Dest : DestBase { }

                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDto(Source source);

                    internal static bool IsPositive(Source source) => source.Value > 0;
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("if (IsPositive(source))", generated);
        Assert.Contains("__result.Value = source.Value", generated);
    }
}
