using System.Linq;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

/// <summary>
/// Constructor selection through the shared ForgeMatching.SelectConstructor: parameter types of any kind
/// (arrays included), nullable-annotation-insensitive matching, and FKF503 reported by the generator for
/// destinations that can't be constructed at all.
/// </summary>
public sealed class ConstructorSelectionTests : GeneratorTestBase
{
    [Fact]
    public void ArrayParameter_Binds()
    {
        // Array types have no declared accessibility; they used to make the constructor non-viable (FKF502).
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public int[] Values { get; set; } = new int[0]; }
                public class Dst
                {
                    public Dst(int[] values) { Values = values; }
                    public int[] Values { get; }
                }
                [Forge] public static partial class F { public static partial Dst To(Src source); }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("new Dst(source.Values)", generated);
    }

    [Fact]
    public void NestedNullableAnnotationDifference_Binds()
    {
        const string source = """
            #nullable enable
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public List<string?> Tags { get; set; } = new(); }
                public class Dst
                {
                    public Dst(List<string> tags) { Tags = tags; }
                    public List<string> Tags { get; }
                }
                [Forge] public static partial class F { public static partial Dst To(Src source); }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("new Dst(source.Tags)", generated);
    }

    [Fact]
    public void NullableValueParameter_Unwraps()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public int? Age { get; set; } }
                public class Dst
                {
                    public Dst(int age) { Age = age; }
                    public int Age { get; }
                }
                [Forge] public static partial class F { public static partial Dst To(Src source); }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("new Dst(source.Age.Value)", generated);
    }

    [Fact]
    public void AbstractDestination_FKF503Only_NothingGenerated()
    {
        // A public constructor on an abstract class used to produce `new Dst()` (CS0144).
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; }
                public abstract class Dst { public Dst() { } public string Name { get; set; } = ""; }
                [Forge] public static partial class F { public static partial Dst To(Src source); }
            }
            """;

        var result = RunGenerator(source);
        Assert.Single(result.Diagnostics, d => d.Id == "FKF503");
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF502");
        Assert.Empty(result.RunResult.GeneratedTrees);
    }

    [Fact]
    public void InterfaceDestination_FKF503Only()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; }
                public interface IDst { string Name { get; set; } }
                [Forge] public static partial class F { public static partial IDst To(Src source); }
            }
            """;

        var result = RunGenerator(source);
        Assert.Single(result.Diagnostics, d => d.Id == "FKF503");
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF502");
    }

    [Fact]
    public void InternalParameterizedConstructor_SameAssembly_Used()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; }
                public class Dst
                {
                    internal Dst(string name) { Name = name; }
                    public string Name { get; }
                }
                [Forge] public static partial class F { public static partial Dst To(Src source); }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("new Dst(source.Name)", generated);
    }
}
