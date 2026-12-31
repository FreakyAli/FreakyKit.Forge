using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// Shared per-member decisions (ForgeMatching.DecideMember) at runtime: members a [ForgeIncludes] profile assigns
/// that the consuming method can't map itself, collections skipped because their elements need a disabled nested
/// forge method, and destination properties with a private setter.
/// </summary>
public sealed class MemberDecisionRuntimeTests : RuntimeScenarioTestBase
{
    [Fact]
    public void ProfileAssignsMembersConsumingMethodCantMap()
    {
        // Home needs the profile's nested forge method; CustomerName needs the profile's flattening
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Customer { public string Name { get; set; } = ""; }
                public class SrcBase
                {
                    public Address Home { get; set; } = new();
                    public Customer Customer { get; set; } = new();
                }
                public class Src : SrcBase { public int Id { get; set; } }
                public class DstBase
                {
                    public AddressDto Home { get; set; } = new();
                    public string CustomerName { get; set; } = "";
                }
                public class Dst : DstBase { public int Id { get; set; } }

                [Forge] public static partial class BaseForges
                {
                    [ForgeMethod(AllowNestedForging = true, AllowFlattening = true)]
                    public static partial DstBase ToBase(SrcBase source);
                    public static partial AddressDto ToAddress(Address source);
                }
                [Forge, ForgeIncludes(typeof(BaseForges))]
                public static partial class F { public static partial Dst To(Src source); }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var d = F.To(new Src { Id = 7, Home = new Address { City = "Oslo" }, Customer = new Customer { Name = "Ann" } });
                        return $"{d.Id}|{d.Home.City}|{d.CustomerName}";
                    }
                }
            }
            """);
        Assert.Equal("7|Oslo|Ann", result);
    }

    [Fact]
    public void CollectionNeedingDisabledNestedForge_KeepsDestinationValue()
    {
        var result = RunScenario("""
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace S
            {
                public class Order { public int Id { get; set; } }
                public class OrderDto { public int Id { get; set; } }
                public class Src
                {
                    public string Name { get; set; } = "";
                    public List<Order> Orders { get; set; } = new();
                    public Dictionary<string, Order> ByKey { get; set; } = new();
                }
                public class Dst
                {
                    public string Name { get; set; } = "";
                    public List<OrderDto> Orders { get; set; } = new() { new OrderDto { Id = -1 } };
                    public Dictionary<string, OrderDto> ByKey { get; set; } = new();
                }
                [Forge] public static partial class F
                {
                    public static partial OrderDto ToOrder(Order source);
                    public static partial Dst To(Src source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var src = new Src { Name = "n" };
                        src.Orders.Add(new Order { Id = 1 });
                        src.ByKey["a"] = new Order { Id = 2 };
                        var d = F.To(src);
                        return $"{d.Name}|{d.Orders.Count}:{d.Orders[0].Id}|{d.ByKey.Count}";
                    }
                }
            }
            """);
        Assert.Equal("n|1:-1|0", result);
    }

    [Fact]
    public void PrivateSetter_KeepsValueInCreateAndUpdate()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Src { public string Name { get; set; } = ""; public int Id { get; set; } }
                public class Dst
                {
                    public string Name { get; private set; } = "initial";
                    public int Id { get; set; }
                }
                [Forge] public static partial class F
                {
                    public static partial Dst To(Src source);
                    public static partial void Update(Src source, Dst dest);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var created = F.To(new Src { Name = "x", Id = 1 });
                        var updated = new Dst();
                        F.Update(new Src { Name = "y", Id = 2 }, updated);
                        return $"{created.Name}:{created.Id}|{updated.Name}:{updated.Id}";
                    }
                }
            }
            """);
        Assert.Equal("initial:1|initial:2", result);
    }
}
