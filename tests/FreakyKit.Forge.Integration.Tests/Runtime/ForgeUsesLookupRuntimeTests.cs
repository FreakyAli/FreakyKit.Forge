using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// Converter and nested forge lookup across [ForgeUses] classes, as decided by the shared lookup
/// (ForgeMatching.FindConverter / FindNestedForge) that the analyzer also uses.
/// </summary>
public sealed class ForgeUsesLookupRuntimeTests : RuntimeScenarioTestBase
{
    [Fact]
    public void ConverterOnForgeUsesClass_WinsOverLocalNestedForge()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Person { public Address Home { get; set; } = new(); }
                public class PersonDto { public AddressDto Home { get; set; } = new(); }

                [Forge]
                public static partial class Converters
                {
                    [ForgeConverter]
                    public static AddressDto Convert(Address a) => new AddressDto { City = "converted:" + a.City };
                }

                [Forge]
                [ForgeUses(typeof(Converters))]
                public static partial class PersonForges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial PersonDto ToDto(Person source);
                    public static partial AddressDto ToAddressDto(Address source);
                }

                public static class Scenario
                {
                    public static string Run() => PersonForges.ToDto(new Person { Home = new Address { City = "Oslo" } }).Home.City;
                }
            }
            """);
        Assert.Equal("converted:Oslo", result);
    }

    [Fact]
    public void InternalNestedForgeOnForgeUsesClass_Called()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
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

                public static class Scenario
                {
                    public static string Run() => PersonForges.ToDto(new Person { Home = new Address { City = "Oslo" } }).Home.City;
                }
            }
            """);
        Assert.Equal("Oslo", result);
    }
}
