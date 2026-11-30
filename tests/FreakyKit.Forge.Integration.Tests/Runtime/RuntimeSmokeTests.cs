using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

public sealed class RuntimeSmokeTests : RuntimeScenarioTestBase
{
    [Fact]
    public void BasicMapping_CopiesValues_AndExtensionMethodWorks()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Person    { public string Name { get; set; } = ""; public int Age { get; set; } }
                public class PersonDto { public string Name { get; set; } = ""; public int Age { get; set; } }

                [Forge]
                public static partial class PersonForges
                {
                    public static partial PersonDto ToDto(Person source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var p = new Person { Name = "Ada", Age = 36 };
                        var a = PersonForges.ToDto(p);
                        var b = p.ToDto();
                        return $"{a.Name}|{a.Age}|{b.Name}|{b.Age}";
                    }
                }
            }
            """);

        Assert.Equal("Ada|36|Ada|36", result);
    }
}
