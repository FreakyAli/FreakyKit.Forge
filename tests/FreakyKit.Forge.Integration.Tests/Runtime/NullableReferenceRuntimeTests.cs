using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// Nullable reference types are on by default in new .NET projects, so `Address?` members are the
/// norm. A `?` annotation on a reference type is not a different type and must not block nested
/// forging, converters, collections, hooks, or cross-class lookups.
/// </summary>
public sealed class NullableReferenceRuntimeTests : RuntimeScenarioTestBase
{
    private const string Types = """
                public class Address    { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
        """;

    private static string Scenario(string members, string dtoMembers, string forgeBody, string run, string extraTypes = "") => $$"""
        using System.Collections.Generic;
        using System.Linq;
        using FreakyKit.Forge;
        namespace S
        {
        {{Types}}
            {{extraTypes}}
            public class Person    { {{members}} }
            public class PersonDto { {{dtoMembers}} }

            [Forge]
            public static partial class Forges
            {
                {{forgeBody}}
            }

            public static class Scenario
            {
                public static string Run() { {{run}} }
            }
        }
        """;

    [Theory]
    [InlineData("Address?", "AddressDto?")]
    [InlineData("Address?", "AddressDto")]
    [InlineData("Address", "AddressDto?")]
    public void NestedForging_WithNullableAnnotations(string srcType, string destType)
    {
        var result = RunScenario(Scenario(
            $"public {srcType} Home {{ get; set; }} = new();",
            $"public {destType} Home {{ get; set; }} = new();",
            """
                public static partial AddressDto ToAddressDto(Address source);
                [ForgeMethod(AllowNestedForging = true)]
                public static partial PersonDto ToDto(Person source);
            """,
            """return Forges.ToDto(new Person { Home = new Address { City = "Rome" } }).Home!.City;"""));
        Assert.Equal("Rome", result);
    }

    [Fact]
    public void NestedForging_AnnotatedMethodParameterAndReturn()
    {
        var result = RunScenario(Scenario(
            "public Address? Home { get; set; }",
            "public AddressDto? Home { get; set; }",
            """
                public static partial AddressDto? ToAddressDto(Address? source);
                [ForgeMethod(AllowNestedForging = true)]
                public static partial PersonDto ToDto(Person source);
            """,
            """
                var a = Forges.ToDto(new Person { Home = new Address { City = "Pune" } }).Home!.City;
                var b = Forges.ToDto(new Person { Home = null }).Home == null;
                return $"{a}|{b}";
            """));
        Assert.Equal("Pune|True", result);
    }

    [Theory]
    [InlineData("List<Address>?", "List<AddressDto>?")]
    [InlineData("List<Address?>", "List<AddressDto?>")]
    [InlineData("List<Address>", "List<AddressDto>?")]
    public void CollectionOfNested_WithNullableAnnotations(string srcType, string destType)
    {
        var result = RunScenario(Scenario(
            $"public {srcType} Homes {{ get; set; }} = new();",
            $"public {destType} Homes {{ get; set; }} = new();",
            """
                public static partial AddressDto ToAddressDto(Address source);
                [ForgeMethod(AllowNestedForging = true)]
                public static partial PersonDto ToDto(Person source);
            """,
            """
                var dto = Forges.ToDto(new Person { Homes = new() { new Address { City = "A" }, new Address { City = "B" } } });
                return string.Join(",", dto.Homes!.Select(h => h!.City));
            """));
        Assert.Equal("A,B", result);
    }

    [Fact]
    public void Converter_WithNullableAnnotatedTypes()
    {
        var result = RunScenario(Scenario(
            "public string? Code { get; set; }",
            "public int Code { get; set; }",
            """
                [ForgeConverter] public static int Parse(string? value) => value == null ? -1 : int.Parse(value);
                public static partial PersonDto ToDto(Person source);
            """,
            """return $"{Forges.ToDto(new Person { Code = "42" }).Code}|{Forges.ToDto(new Person { Code = null }).Code}";"""));
        Assert.Equal("42|-1", result);
    }

    [Fact]
    public void Hooks_WithNullableAnnotatedParameters()
    {
        var result = RunScenario(Scenario(
            "public string Name { get; set; } = \"\";",
            "public string Name { get; set; } = \"\"; public string? Note { get; set; }",
            """
                public static partial PersonDto? ToDto(Person? source);
                static partial void OnAfterToDto(Person? source, PersonDto? result);
                static partial void OnAfterToDto(Person? source, PersonDto? result) { if (result != null) result.Note = "hooked"; }
            """,
            """return Forges.ToDto(new Person { Name = "X" })!.Note ?? "<no hook>";"""));
        Assert.Equal("hooked", result);
    }

    [Fact]
    public void ForgeUses_NestedForging_WithNullableAnnotations()
    {
        var result = RunScenario($$"""
            using FreakyKit.Forge;
            namespace S
            {
            {{Types}}
                public class Person    { public Address? Home { get; set; } }
                public class PersonDto { public AddressDto? Home { get; set; } }

                [Forge] public static partial class AddressForges { public static partial AddressDto ToAddressDto(Address source); }

                [Forge]
                [ForgeUses(typeof(AddressForges))]
                public static partial class Forges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial PersonDto ToDto(Person source);
                }

                public static class Scenario
                {
                    public static string Run() => Forges.ToDto(new Person { Home = new Address { City = "Cusco" } }).Home!.City;
                }
            }
            """);
        Assert.Equal("Cusco", result);
    }

    [Fact]
    public void UpdateMethod_WithNestedNullableMember()
    {
        var result = RunScenario(Scenario(
            "public Address? Home { get; set; }",
            "public AddressDto? Home { get; set; }",
            """
                public static partial AddressDto ToAddressDto(Address source);
                [ForgeMethod(AllowNestedForging = true)]
                public static partial void Apply(Person source, PersonDto target);
            """,
            """
                var target = new PersonDto();
                Forges.Apply(new Person { Home = new Address { City = "Accra" } }, target);
                return target.Home!.City;
            """));
        Assert.Equal("Accra", result);
    }

    [Fact]
    public void Polymorphic_WithNullableAnnotatedSignatures()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Animal { public string Name { get; set; } = ""; }
                public class Dog : Animal { public string Breed { get; set; } = ""; }
                public class AnimalDto { public string Name { get; set; } = ""; }
                public class DogDto : AnimalDto { public string Breed { get; set; } = ""; }

                [Forge]
                public static partial class AnimalForges
                {
                    public static partial DogDto? MapDog(Dog? source);
                    [ForgePolymorphic(typeof(Dog), nameof(MapDog))]
                    public static partial AnimalDto? MapAny(Animal? source);
                }

                public static class Scenario
                {
                    public static string Run() => ((DogDto)AnimalForges.MapAny(new Dog { Name = "Rex", Breed = "Pug" })!).Breed;
                }
            }
            """);
        Assert.Equal("Pug", result);
    }

    [Fact]
    public void Flattening_WithNullableIntermediateAndLeaf()
    {
        var result = RunScenario(Scenario(
            "public Address? Address { get; set; }",
            "public string? AddressCity { get; set; }",
            """
                [ForgeMethod(AllowFlattening = true)]
                public static partial PersonDto ToDto(Person source);
            """,
            """
                var a = Forges.ToDto(new Person { Address = new Address { City = "Bern" } }).AddressCity;
                var b = Forges.ToDto(new Person { Address = null }).AddressCity;
                return $"{a}|{b ?? "<null>"}";
            """));
        Assert.Equal("Bern|<null>", result);
    }
}
