using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// The usual project layout: entities, DTOs, and mappers in different namespaces. The generated file
/// must see the same types the forge class's own file sees, so it carries over that file's usings.
/// </summary>
public sealed class NamespaceLayoutRuntimeTests : RuntimeScenarioTestBase
{
    private const string TypesInOtherNamespaces = """
        namespace Shop.Data
        {
            public class Address  { public string City { get; set; } = ""; }
            public class Customer { public string Name { get; set; } = ""; public Address Home { get; set; } = new(); public System.Collections.Generic.List<Address> Past { get; set; } = new(); }
        }
        namespace Shop.Dtos
        {
            public class AddressDto  { public string City { get; set; } = ""; }
            public class CustomerDto { public string Name { get; set; } = ""; public AddressDto Home { get; set; } = new(); public System.Collections.Generic.List<AddressDto> Past { get; set; } = new(); }
        }
        """;

    private const string ScenarioBody = """
                public static string Run()
                {
                    var c = new Shop.Data.Customer { Name = "Mo", Home = new() { City = "Fez" }, Past = new() { new() { City = "Rabat" } } };
                    var dto = Shop.Mapping.CustomerForges.ToDto(c);
                    var viaExtension = c.ToDto();
                    var viaExpression = Shop.Mapping.CustomerForges.ToDtoExpression.Compile()(c);
                    return $"{dto.Name}|{dto.Home.City}|{dto.Past[0].City}|{viaExtension.Name}|{viaExpression.Home.City}";
                }
        """;

    [Fact]
    public void FileLevelUsings_AreVisibleToGeneratedCode()
    {
        var result = RunScenario($$"""
            using FreakyKit.Forge;
            using Shop.Data;
            using Shop.Dtos;

            {{TypesInOtherNamespaces}}

            namespace Shop.Mapping
            {
                [Forge]
                public static partial class CustomerForges
                {
                    public static partial AddressDto ToAddressDto(Address source);
                    [ForgeMethod(AllowNestedForging = true, GenerateExpression = true)]
                    public static partial CustomerDto ToDto(Customer source);
                }

                public static class Scenario
                {
            {{ScenarioBody}}
                }
            }
            """);
        Assert.Equal("Mo|Fez|Rabat|Mo|Fez", result);
    }

    [Fact]
    public void NamespaceLevelUsings_AreVisibleToGeneratedCode()
    {
        var result = RunScenario($$"""
            {{TypesInOtherNamespaces}}

            namespace Shop.Mapping
            {
                using FreakyKit.Forge;
                using Shop.Data;
                using Dtos = Shop.Dtos;

                [Forge]
                public static partial class CustomerForges
                {
                    public static partial Dtos.AddressDto ToAddressDto(Address source);
                    [ForgeMethod(AllowNestedForging = true, GenerateExpression = true)]
                    public static partial Dtos.CustomerDto ToDto(Customer source);
                }

                public static class Scenario
                {
            {{ScenarioBody}}
                }
            }
            """);
        Assert.Equal("Mo|Fez|Rabat|Mo|Fez", result);
    }
}
