using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// Constructor selection (shared ForgeMatching.SelectConstructor): parameters of array and generic types,
/// nullable unwrapping, and internal constructors in the forge assembly.
/// </summary>
public sealed class ConstructorRuntimeTests : RuntimeScenarioTestBase
{
    [Fact]
    public void ArrayAndGenericParameters_Bind()
    {
        var result = RunScenario("""
            #nullable enable
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace S
            {
                public class Src
                {
                    public int[] Values { get; set; } = new[] { 1, 2, 3 };
                    public List<string?> Tags { get; set; } = new() { "a", "b" };
                }
                public class Dst
                {
                    public Dst(int[] values, List<string> tags) { Values = values; Tags = tags; }
                    public int[] Values { get; }
                    public List<string> Tags { get; }
                }
                [Forge] public static partial class F { public static partial Dst To(Src source); }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var d = F.To(new Src());
                        return $"{d.Values.Length}|{string.Join(",", d.Tags)}";
                    }
                }
            }
            """);
        Assert.Equal("3|a,b", result);
    }

    [Fact]
    public void InternalConstructor_NullableUnwrapWithDefault()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Src { [ForgeMap("Age", DefaultValue = 18)] public int? Age { get; set; } public string Name { get; set; } = ""; }
                public class Dst
                {
                    internal Dst(string name, int age) { Name = name; Age = age; }
                    public string Name { get; }
                    public int Age { get; }
                }
                [Forge] public static partial class F { public static partial Dst To(Src source); }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var a = F.To(new Src { Name = "Ann", Age = null });
                        var b = F.To(new Src { Name = "Bob", Age = 40 });
                        return $"{a.Name}:{a.Age}|{b.Name}:{b.Age}";
                    }
                }
            }
            """);
        Assert.Equal("Ann:18|Bob:40", result);
    }
}
