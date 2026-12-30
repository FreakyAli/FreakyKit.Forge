using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// A forge-shaped partial method implemented by hand in an implicit-mode forge class builds (no second generated
/// body, CS0757), runs the hand-written code, and can be called as a nested forge method by generated methods.
/// </summary>
public sealed class HandWrittenImplementationRuntimeTests : RuntimeScenarioTestBase
{
    [Fact]
    public void HandWrittenMethod_BuildsAndRunsAlongsideGenerated()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Src { public string Name { get; set; } = ""; public Address Home { get; set; } = new(); }
                public class Dst { public string Name { get; set; } = ""; public AddressDto Home { get; set; } = new(); }

                [Forge]
                public static partial class F
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial Dst To(Src source);

                    public static partial AddressDto ToAddress(Address source);
                    public static partial AddressDto ToAddress(Address source) => new AddressDto { City = source.City.ToUpperInvariant() };
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var d = F.To(new Src { Name = "Ann", Home = new Address { City = "oslo" } });
                        var direct = F.ToAddress(new Address { City = "rome" });
                        return $"{d.Name}|{d.Home.City}|{direct.City}";
                    }
                }
            }
            """);
        Assert.Equal("Ann|OSLO|ROME", result);
    }
}
