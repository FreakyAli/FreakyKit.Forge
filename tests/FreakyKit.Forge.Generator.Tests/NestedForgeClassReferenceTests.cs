using System.Linq;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

/// <summary>
/// Forge classes declared inside another class must be usable from [ForgeUses] and [ForgeIncludes].
/// Previously their display name (Ns.Outer.Inner) was looked up as a metadata name (which needs
/// Ns.Outer+Inner), so they were reported as not found (FKF520 / FKF533).
/// </summary>
public sealed class NestedForgeClassReferenceTests : GeneratorTestBase
{
    [Fact]
    public void ForgeUses_NestedForgeClass_NestedForgingResolves()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class A    { public string Name { get; set; } = ""; }
                public class ADto { public string Name { get; set; } = ""; }
                public class B    { public A Inner { get; set; } = new(); }
                public class BDto { public ADto Inner { get; set; } = new(); }

                public static partial class Mappers
                {
                    [Forge]
                    public static partial class AForges
                    {
                        public static partial ADto ToA(A source);
                    }
                }

                [Forge]
                [ForgeUses(typeof(Mappers.AForges))]
                public static partial class BForges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial BDto ToB(B source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF520");
        var generated = AssertGeneratedFiles(result, 2);
        Assert.Contains("global::TestNs.Mappers.AForges.ToA(source.Inner)", generated);
    }

    [Fact]
    public void ForgeUses_DoublyNestedForgeClass_Resolves()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs.Deep
            {
                public class A    { public string Name { get; set; } = ""; }
                public class ADto { public string Name { get; set; } = ""; }
                public class B    { public A Inner { get; set; } = new(); }
                public class BDto { public ADto Inner { get; set; } = new(); }

                public static partial class Level1
                {
                    public static partial class Level2
                    {
                        [Forge]
                        public static partial class AForges
                        {
                            public static partial ADto ToA(A source);
                        }
                    }
                }

                [Forge]
                [ForgeUses(typeof(Level1.Level2.AForges))]
                public static partial class BForges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial BDto ToB(B source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        Assert.Contains("global::TestNs.Deep.Level1.Level2.AForges.ToA(source.Inner)", AssertGeneratedFiles(result, 2));
    }

    [Fact]
    public void ForgeUses_NestedForgeClassInGlobalNamespace_Resolves()
    {
        const string source = """
            using FreakyKit.Forge;

            public class A    { public string Name { get; set; } = ""; }
            public class ADto { public string Name { get; set; } = ""; }
            public class B    { public A Inner { get; set; } = new(); }
            public class BDto { public ADto Inner { get; set; } = new(); }

            public static partial class Mappers
            {
                [Forge]
                public static partial class AForges
                {
                    public static partial ADto ToA(A source);
                }
            }

            [Forge]
            [ForgeUses(typeof(Mappers.AForges))]
            public static partial class BForges
            {
                [ForgeMethod(AllowNestedForging = true)]
                public static partial BDto ToB(B source);
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        Assert.Contains("global::Mappers.AForges.ToA(source.Inner)", AssertGeneratedFiles(result, 2));
    }

    [Fact]
    public void ForgeUses_NestedForgeClass_ConverterResolves()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public int Zip { get; set; } }
                public class Dest   { public string Zip { get; set; } = ""; }

                public static partial class Helpers
                {
                    [Forge]
                    public static partial class Converters
                    {
                        [ForgeConverter]
                        public static string ZipToString(int zip) => zip.ToString();
                    }
                }

                [Forge]
                [ForgeUses(typeof(Helpers.Converters))]
                public static partial class Forges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        Assert.Contains("ZipToString(source.Zip)", AssertSingleGeneratedFile(result));
    }

    [Fact]
    public void ForgeUses_NestedForgeClass_ConditionMethodResolves()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public int Value { get; set; } }
                public class Dest
                {
                    [ForgeMap("Value", Condition = "IsPositive")]
                    public int Value { get; set; }
                }

                public static partial class Helpers
                {
                    [Forge]
                    public static partial class Conditions
                    {
                        public static bool IsPositive(Source source) => source.Value > 0;
                    }
                }

                [Forge]
                [ForgeUses(typeof(Helpers.Conditions))]
                public static partial class Forges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF510");
        Assert.Contains("Conditions.IsPositive(source)", AssertSingleGeneratedFile(result));
    }

    [Fact]
    public void ForgeUses_NestedForgeClass_PolymorphicTargetResolves()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Animal    { public string Name { get; set; } = ""; }
                public class Dog : Animal { public string Breed { get; set; } = ""; }
                public class AnimalDto { public string Name { get; set; } = ""; }
                public class DogDto : AnimalDto { public string Breed { get; set; } = ""; }

                public static partial class Mappers
                {
                    [Forge]
                    public static partial class DogForges
                    {
                        public static partial DogDto MapDog(Dog source);
                    }
                }

                [Forge]
                [ForgeUses(typeof(Mappers.DogForges))]
                public static partial class AnimalForges
                {
                    [ForgePolymorphic(typeof(Dog), "MapDog")]
                    public static partial AnimalDto MapAny(Animal source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        Assert.Contains("global::TestNs.Mappers.DogForges.MapDog(__p0)", AssertGeneratedFiles(result, 2));
    }

    [Fact]
    public void ForgeIncludes_NestedProfileClass_InheritsAssignments()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class BaseEntity { public int Id { get; set; } }
                public class BaseDto    { public int Id { get; set; } }
                public class Person : BaseEntity { public string Name { get; set; } = ""; }
                public class PersonDto : BaseDto  { public string Name { get; set; } = ""; }

                public static partial class Profiles
                {
                    [Forge]
                    public static partial class BaseForges
                    {
                        public static partial BaseDto ToBaseDto(BaseEntity source);
                    }
                }

                [Forge]
                [ForgeIncludes(typeof(Profiles.BaseForges))]
                public static partial class PersonForges
                {
                    public static partial PersonDto ToDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF533" || d.Id == "FKF536");
        var generated = AssertGeneratedFiles(result, 2);
        var personOutput = generated.Substring(generated.IndexOf("PersonDto ToDto("));
        Assert.Contains("__result.Id = source.Id", personOutput);
    }

    [Fact]
    public void ForgeUses_NestedForgeClasses_CircularIncludeStillDetected()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public static partial class Mappers
                {
                    [Forge]
                    [ForgeUses(typeof(Mappers.Second))]
                    public static partial class First { }

                    [Forge]
                    [ForgeUses(typeof(Mappers.First))]
                    public static partial class Second { }
                }
            }
            """;

        var result = RunGenerator(source);
        Assert.Contains(result.Diagnostics, d => d.Id == "FKF522");
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF520");
    }
}
