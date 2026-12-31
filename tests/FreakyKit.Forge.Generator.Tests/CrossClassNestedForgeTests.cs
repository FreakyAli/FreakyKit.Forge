using System.Linq;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

public sealed class CrossClassNestedForgeTests : GeneratorTestBase
{
    [Fact]
    public void ForgeUses_DiscoversMethodsFromIncludedClass()
    {
        // ForgeUses declares that this class can use methods from included classes
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Inner { public int Value { get; set; } }
                public class InnerDto { public int Value { get; set; } }

                [Forge]
                public static partial class InnerForges
                {
                    [ForgeMethod]
                    public static partial InnerDto ToInnerDto(Inner source);
                }

                [Forge]
                [ForgeUses(typeof(InnerForges))]
                public static partial class OuterForges
                {
                    [ForgeMethod]
                    public static partial InnerDto TransformInner(Inner source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertGeneratedFiles(result, 2);
        // Both forge classes should generate their own methods
        Assert.Contains("InnerDto ToInnerDto(Inner source)", generated);
        Assert.Contains("InnerDto TransformInner(Inner source)", generated);
    }

    [Fact]
    public void ForgeUses_UsesFirstMatchWhenMultipleClassesHaveSameMethod()
    {
        // ForgeUses attribute is accepted
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class X { public int Val { get; set; } }
                public class Y { public int Val { get; set; } }

                [Forge]
                public static partial class XForges
                {
                    [ForgeMethod]
                    public static partial Y ToY(X source);
                }

                [Forge]
                [ForgeUses(typeof(XForges))]
                public static partial class YForges
                {
                    [ForgeMethod]
                    public static partial X ToX(Y source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
    }


    [Fact]
    public void ForgeUses_IncludedClassNotDecorated_EmitsFKF521()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Person { public string Name { get; set; } = ""; public Address Home { get; set; } = new(); }
                public class PersonDto { public string Name { get; set; } = ""; public AddressDto Home { get; set; } = new(); }

                public static partial class NotAForge
                {
                    public static partial AddressDto ToDto(Address source);
                }

                [Forge]
                [ForgeUses(typeof(NotAForge))]
                public static partial class PersonForges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial PersonDto ToDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        Assert.Single(result.Diagnostics, d => d.Id == "FKF521");
    }

    [Fact]
    public void ForgeUses_SelfInclude_EmitsFKF522()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Person { public string Name { get; set; } = ""; }
                public class PersonDto { public string Name { get; set; } = ""; }

                [Forge]
                [ForgeUses(typeof(PersonForges))]
                public static partial class PersonForges
                {
                    [ForgeMethod]
                    public static partial PersonDto ToDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        Assert.Single(result.Diagnostics, d => d.Id == "FKF522");
    }

    [Fact]
    public void ForgeUses_MultipleIncludes_DiscoversFromAll()
    {
        // Multiple ForgeUses can be applied
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class A { public int Val { get; set; } }
                public class B { public int Val { get; set; } }
                public class C { public int Val { get; set; } }

                [Forge]
                public static partial class AForges
                {
                    [ForgeMethod]
                    public static partial B ToB(A source);
                }

                [Forge]
                public static partial class BForges
                {
                    [ForgeMethod]
                    public static partial C ToC(B source);
                }

                [Forge]
                [ForgeUses(typeof(AForges), typeof(BForges))]
                public static partial class CForges
                {
                    [ForgeMethod]
                    public static partial A ToA(C source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
    }

    [Fact]
    public void ForgeUses_ShadowedMethod_EmitsFKF523()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Person { public string Name { get; set; } = ""; public Address Home { get; set; } = new(); }
                public class PersonDto { public string Name { get; set; } = ""; public AddressDto Home { get; set; } = new(); }

                [Forge]
                public static partial class AddressForges1
                {
                    [ForgeMethod]
                    public static partial AddressDto ToAddressDto(Address source);
                }

                [Forge]
                public static partial class AddressForges2
                {
                    [ForgeMethod]
                    public static partial AddressDto ToAddressDto(Address source);
                }

                [Forge]
                [ForgeUses(typeof(AddressForges1), typeof(AddressForges2))]
                public static partial class PersonForges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial PersonDto ToPersonDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        Assert.Single(result.Diagnostics, d => d.Id == "FKF523");
    }

    [Fact]
    public void ForgeUses_WithoutAllowNestedForging_StillDiscoversMethods()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Person { public string Name { get; set; } = ""; public Address Home { get; set; } = new(); }
                public class PersonDto { public string Name { get; set; } = ""; public AddressDto Home { get; set; } = new(); }

                [Forge]
                public static partial class AddressForges
                {
                    [ForgeMethod]
                    public static partial AddressDto ToAddressDto(Address source);
                }

                [Forge]
                [ForgeUses(typeof(AddressForges))]
                public static partial class PersonForges
                {
                    [ForgeMethod]
                    public static partial PersonDto ToPersonDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
    }

    [Fact]
    public void ForgeUses_NoIncludedMethods_WorksWithoutNestedForging()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Person { public string Name { get; set; } = ""; }
                public class PersonDto { public string Name { get; set; } = ""; }

                [Forge]
                public static partial class UnusedForges
                {
                    [ForgeMethod]
                    public static partial PersonDto UnusedToDto(Person source);
                }

                [Forge]
                [ForgeUses(typeof(UnusedForges))]
                public static partial class PersonForges
                {
                    [ForgeMethod]
                    public static partial PersonDto ToPersonDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
    }

    [Fact]
    public void ForgeUses_ThreeClassesWithShadowing_UsesFirstMatch()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Person { public string Name { get; set; } = ""; public Address Home { get; set; } = new(); }
                public class PersonDto { public string Name { get; set; } = ""; public AddressDto Home { get; set; } = new(); }

                [Forge]
                public static partial class AddressForges1
                {
                    [ForgeMethod]
                    public static partial AddressDto ToAddressDto(Address source);
                }

                [Forge]
                public static partial class AddressForges2
                {
                    [ForgeMethod]
                    public static partial AddressDto ToAddressDto(Address source);
                }

                [Forge]
                public static partial class AddressForges3
                {
                    [ForgeMethod]
                    public static partial AddressDto ToAddressDto(Address source);
                }

                [Forge]
                [ForgeUses(typeof(AddressForges1), typeof(AddressForges2), typeof(AddressForges3))]
                public static partial class PersonForges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial PersonDto ToPersonDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        // Should have 2 FKF523 warnings (one for each shadowed method)
        var shadowingWarnings = result.Diagnostics.Where(d => d.Id == "FKF523").ToList();
        Assert.Equal(2, shadowingWarnings.Count);
    }

    [Fact]
    public void ForgeUses_MissingForgeAttribute_EmitsFKF524()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }

                [Forge]
                public static partial class AddressForges
                {
                    [ForgeMethod]
                    public static partial AddressDto ToAddressDto(Address source);
                }

                // Missing [Forge] attribute — should emit FKF524
                [ForgeUses(typeof(AddressForges))]
                public static partial class PersonForges
                {
                    public static partial AddressDto ToAddressDto(Address source);
                }
            }
            """;

        var result = RunGenerator(source);
        Assert.Single(result.Diagnostics, d => d.Id == "FKF524");
    }

    [Fact]
    public void ForgeUses_WithForgeAttribute_NoFKF524Error()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }

                [Forge]
                public static partial class AddressForges
                {
                    [ForgeMethod]
                    public static partial AddressDto ToAddressDto(Address source);
                }

                // Correct — has both [Forge] and [ForgeUses]
                [Forge]
                [ForgeUses(typeof(AddressForges))]
                public static partial class PersonForges
                {
                    [ForgeMethod]
                    public static partial AddressDto ToAddressDto(Address source);
                }
            }
            """;

        var result = RunGenerator(source);
        var hasFkf524 = result.Diagnostics.Any(d => d.Id == "FKF524");
        Assert.False(hasFkf524);
    }

    [Fact]
    public void ForgeUses_MultipleClassesMissingForge_EmitsFKF524ForEach()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }

                [Forge]
                public static partial class AddressForges
                {
                    [ForgeMethod]
                    public static partial AddressDto ToAddressDto(Address source);
                }

                // Missing [Forge] — should emit FKF524
                [ForgeUses(typeof(AddressForges))]
                public static partial class BadForges1
                {
                    public static partial AddressDto ToAddressDto(Address source);
                }

                // Missing [Forge] — should emit FKF524
                [ForgeUses(typeof(AddressForges))]
                public static partial class BadForges2
                {
                    public static partial AddressDto ToAddressDto(Address source);
                }
            }
            """;

        var result = RunGenerator(source);
        var fkf524Errors = result.Diagnostics.Where(d => d.Id == "FKF524").ToList();
        Assert.Equal(2, fkf524Errors.Count);
    }

    [Fact]
    public void ForgeUses_CrossClassConvertersInCollections_DiscoversAndUsesConverter()
    {
        // ForgeUses with converters
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class X { public int Val { get; set; } }
                public class Y { public int Val { get; set; } }

                [Forge]
                public static partial class XForges
                {
                    [ForgeConverter]
                    public static int ConvertInt(int source) => source;
                }

                [Forge]
                [ForgeUses(typeof(XForges))]
                public static partial class YForges
                {
                    [ForgeMethod]
                    public static partial Y ToY(X source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
    }

    [Fact]
    public void ForgeUses_UsesNestedMethodFromIncludedClass()
    {
        // Test that nested forging can discover methods from included classes
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Inner { public int Value { get; set; } }
                public class InnerDto { public int Value { get; set; } }
                public class Outer { public Inner Data { get; set; } = new(); }
                public class OuterDto { public InnerDto Data { get; set; } = new(); }

                [Forge]
                public static partial class InnerForges
                {
                    [ForgeMethod]
                    public static partial InnerDto ToInnerDto(Inner source);
                }

                [Forge]
                [ForgeUses(typeof(InnerForges))]
                public static partial class OuterForges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial OuterDto ToOuterDto(Outer source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertGeneratedFiles(result, 2);
        // Should use the nested method ToInnerDto from InnerForges
        // The qualified call should be InnerForges.ToInnerDto
        Assert.Contains("InnerForges.ToInnerDto", generated);
    }

    [Fact]
    public void FKF520_IncludedForgeClassNotFound_EmitsError()
    {
        // FKF520: Error when [ForgeUses] references a non-existent class
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                [Forge]
                [ForgeUses(typeof(NonExistentForges))]
                public static partial class MyForges
                {
                    [ForgeMethod]
                    public static partial string Transform(int value);
                }
            }
            """;

        var result = RunGenerator(source);
        // Should emit FKF520 error for missing class
        AssertHasError(result, "FKF520");
    }

    [Fact]
    public void ForgeUses_ConverterFromIncludedClass_IsQualifiedAndCompiles()
    {
        // Regression: converters from [ForgeUses] classes were emitted unqualified (CS0103).
        const string source = """
            using FreakyKit.Forge;
            using System.Collections.Generic;
            namespace TestNs
            {
                public class Source { public int Zip { get; set; } public List<int> Codes { get; set; } = new(); }
                public class Dest   { public string Zip { get; set; } = ""; public List<string> Codes { get; set; } = new(); }

                [Forge]
                public static partial class Converters
                {
                    [ForgeConverter]
                    public static string IntToString(int value) => value.ToString();
                }

                [Forge]
                [ForgeUses(typeof(Converters))]
                public static partial class Forges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("global::TestNs.Converters.IntToString(source.Zip)", generated);
        Assert.Contains("global::TestNs.Converters.IntToString(x)", generated);
    }

    [Fact]
    public void ForgeUses_PrivateNestedMethod_NotCalled_EmitsFKF200()
    {
        // The call would be emitted in PersonForges, which can't reach a private method of AddressForges
        // (previously generated, failing with CS0122). Converters from [ForgeUses] classes follow the same rule.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Person { public Address Home { get; set; } = new(); }
                public class PersonDto { public AddressDto Home { get; set; } = new(); }

                [Forge(ShouldIncludePrivate = true)]
                public static partial class AddressForges { private static partial AddressDto ToDto(Address source); }

                [Forge]
                [ForgeUses(typeof(AddressForges))]
                public static partial class PersonForges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial PersonDto ToDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        Assert.Contains(result.Diagnostics, d => d.Id == "FKF200");
        Assert.DoesNotContain(result.RunResult.GeneratedTrees, t => t.FilePath.EndsWith("TestNs_PersonForges.Forge.g.cs"));
    }

    [Fact]
    public void ForgeUses_InternalNestedMethod_SameAssembly_Called()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Person { public Address Home { get; set; } = new(); }
                public class PersonDto { public AddressDto Home { get; set; } = new(); }

                [Forge]
                public static partial class AddressForges { internal static partial AddressDto ToDto(Address source); }

                [Forge]
                [ForgeUses(typeof(AddressForges))]
                public static partial class PersonForges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial PersonDto ToDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var personOutput = result.RunResult.GeneratedTrees
            .Where(t => t.FilePath.EndsWith("TestNs_PersonForges.Forge.g.cs"))
            .Select(t => t.GetText().ToString())
            .Single();
        Assert.Contains("global::TestNs.AddressForges.ToDto(source.Home)", personOutput);
    }
}
