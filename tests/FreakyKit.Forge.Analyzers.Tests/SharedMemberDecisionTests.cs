using System.Linq;
using Xunit;

namespace FreakyKit.Forge.Analyzers.Tests;

/// <summary>
/// The analyzer's member diagnostics (FKF100/FKF101/FKF107/FKF202/FKF300) come from the same per-member decisions
/// the generator uses (shared ForgeMatching.DecideMember), including members a [ForgeIncludes] profile assigns.
/// </summary>
public sealed class SharedMemberDecisionTests : AnalyzerTestBase
{
    [Fact]
    public void CollectionElementNeedsNestedForge_NestedDisabled_FKF300()
    {
        const string source = """
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Order { public int Id { get; set; } }
                public class OrderDto { public int Id { get; set; } }
                public class Src { public List<Order> Orders { get; set; } = new(); public string Name { get; set; } = ""; }
                public class Dst { public List<OrderDto> Orders { get; set; } = new(); public string Name { get; set; } = ""; }
                [Forge] public static partial class F
                {
                    public static partial OrderDto ToOrder(Order source);
                    public static partial Dst To(Src source);
                }
            }
            """;
        AssertToolchainContainsDiagnostic(source, "FKF300");
        AssertToolchainNotContainsDiagnostic(source, "FKF200");
    }

    [Fact]
    public void CollectionElementHasConverter_NestedDisabled_NoFKF300()
    {
        // A converter maps the elements, so nested forging isn't needed
        const string source = """
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Order { public int Id { get; set; } }
                public class OrderDto { public int Id { get; set; } }
                public class Src { public List<Order> Orders { get; set; } = new(); }
                public class Dst { public List<OrderDto> Orders { get; set; } = new(); }
                [Forge] public static partial class F
                {
                    [ForgeConverter] public static OrderDto Convert(Order o) => new OrderDto { Id = o.Id };
                    public static partial Dst To(Src source);
                }
            }
            """;
        AssertToolchainNotContainsDiagnostic(source, "FKF300");
        AssertToolchainNotContainsDiagnostic(source, "FKF200");
    }

    [Fact]
    public void ProfileFlattensMember_NoFKF100_NoFKF101()
    {
        // The profile maps CustomerName by flattening Customer.Name; the consuming method doesn't flatten, but
        // the merged profile assignment covers the member and reads Customer.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Customer { public string Name { get; set; } = ""; }
                public class OrderBase { public Customer Customer { get; set; } = new(); }
                public class Order : OrderBase { public int Id { get; set; } }
                public class OrderDtoBase { public string CustomerName { get; set; } = ""; }
                public class OrderDto : OrderDtoBase { public int Id { get; set; } }
                [Forge] public static partial class BaseForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial OrderDtoBase ToBase(OrderBase source);
                }
                [Forge, ForgeIncludes(typeof(BaseForges))]
                public static partial class F { public static partial OrderDto To(Order source); }
            }
            """;
        AssertToolchainNotContainsDiagnostic(source, "FKF100");
        AssertToolchainNotContainsDiagnostic(source, "FKF101");
    }

    [Fact]
    public void ProfileFlattensMember_StrictMapping_NoFKF110_NoFKF111()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Customer { public string Name { get; set; } = ""; }
                public class OrderBase { public Customer Customer { get; set; } = new(); }
                public class Order : OrderBase { public int Id { get; set; } }
                public class OrderDtoBase { public string CustomerName { get; set; } = ""; }
                public class OrderDto : OrderDtoBase { public int Id { get; set; } }
                [Forge] public static partial class BaseForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial OrderDtoBase ToBase(OrderBase source);
                }
                [Forge, ForgeIncludes(typeof(BaseForges))]
                public static partial class F
                {
                    [ForgeMethod(StrictMapping = true)]
                    public static partial OrderDto To(Order source);
                }
            }
            """;
        AssertToolchainNotContainsDiagnostic(source, "FKF110");
        AssertToolchainNotContainsDiagnostic(source, "FKF111");
    }

    [Fact]
    public void ProfileDoesNotMapMember_FKF100StillReported()
    {
        // Without AllowFlattening on the profile method, nobody maps CustomerName
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Customer { public string Name { get; set; } = ""; }
                public class OrderBase { public Customer Customer { get; set; } = new(); public int Id { get; set; } }
                public class Order : OrderBase { }
                public class OrderDtoBase { public string CustomerName { get; set; } = ""; public int Id { get; set; } }
                public class OrderDto : OrderDtoBase { }
                [Forge] public static partial class BaseForges
                {
                    public static partial OrderDtoBase ToBase(OrderBase source);
                }
                [Forge, ForgeIncludes(typeof(BaseForges))]
                public static partial class F { public static partial OrderDto To(Order source); }
            }
            """;
        // On the consuming method F.To (the profile method ToBase reports its own FKF100 for CustomerName too)
        var onConsumer = GetToolchainDiagnostics(source).Where(d =>
            d.Id == "FKF100" &&
            d.Location.SourceTree!.GetText().ToString(d.Location.SourceSpan) == "To" &&
            d.GetMessage().Contains("CustomerName")).ToList();
        Assert.Single(onConsumer);
    }

    [Fact]
    public void ProfileAssignmentShadowedByLocal_SourceMemberItReadIsUnused_FKF111()
    {
        // The profile flattens Customer.Name into CustomerName, but the consuming method maps CustomerName from its
        // own CustomerName member, so the profile assignment isn't kept (FKF537) and nothing reads Customer
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Customer { public string Name { get; set; } = ""; }
                public class OrderBase { public Customer Customer { get; set; } = new(); }
                public class Order : OrderBase { public string CustomerName { get; set; } = ""; }
                public class OrderDtoBase { public string CustomerName { get; set; } = ""; }
                public class OrderDto : OrderDtoBase { }
                [Forge] public static partial class BaseForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial OrderDtoBase ToBase(OrderBase source);
                }
                [Forge, ForgeIncludes(typeof(BaseForges))]
                public static partial class F
                {
                    [ForgeMethod(StrictMapping = true)]
                    public static partial OrderDto To(Order source);
                }
            }
            """;
        var unused = GetToolchainDiagnostics(source).Where(d => d.Id == "FKF111").ToList();
        Assert.Single(unused);
        Assert.Contains("'Order.Customer'", unused[0].GetMessage());
    }

    [Fact]
    public void ProfileAssignsNestedMember_ConsumingNestedDisabled_NoFKF300_NoFKF200()
    {
        // The consuming class has its own Address → AddressDto method but no AllowNestedForging; the profile maps
        // Home, so the member isn't skipped and nothing should warn about it.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class SrcBase { public Address Home { get; set; } = new(); }
                public class Src : SrcBase { public int Id { get; set; } }
                public class DstBase { public AddressDto Home { get; set; } = new(); }
                public class Dst : DstBase { public int Id { get; set; } }
                [Forge] public static partial class BaseForges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial DstBase ToBase(SrcBase source);
                    public static partial AddressDto ToAddress(Address source);
                }
                [Forge, ForgeIncludes(typeof(BaseForges))]
                public static partial class F
                {
                    public static partial AddressDto MapAddress(Address source);
                    public static partial Dst To(Src source);
                }
            }
            """;
        AssertToolchainNotContainsDiagnostic(source, "FKF300");
        AssertToolchainNotContainsDiagnostic(source, "FKF200");
    }

    [Fact]
    public void ConstructorParameterWithForgeMap_SourceMemberNotReportedUnused()
    {
        // The constructor reads FullName through the [ForgeMap]-renamed parameter; no destination member has the
        // key "fullname", which used to make it FKF101.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string FullName { get; set; } = ""; }
                public class Dst
                {
                    public Dst([ForgeMap("FullName")] string name) { Name = name; }
                    public string Name { get; }
                }
                [Forge] public static partial class F { public static partial Dst To(Src source); }
            }
            """;
        AssertToolchainNotContainsDiagnostic(source, "FKF101");
        AssertToolchainNotContainsDiagnostic(source, "FKF042");
    }

    [Fact]
    public void PrivateSetterWithSource_Update_FKF107()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; public int Id { get; set; } }
                public class Dst { public string Name { get; private set; } = ""; public int Id { get; set; } }
                [Forge] public static partial class F
                {
                    public static partial void Update(Src source, Dst dest);
                }
            }
            """;
        AssertToolchainContainsDiagnostic(source, "FKF107");
        AssertToolchainNotContainsDiagnostic(source, "FKF101");
    }

    [Fact]
    public void NullableAnnotationOnlyDifference_NoFKF202()
    {
        const string source = """
            #nullable enable
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string? Name { get; set; } }
                public class Dst { public string Name { get; set; } = ""; }
                [Forge] public static partial class F { public static partial Dst To(Src source); }
            }
            """;
        AssertToolchainNotContainsDiagnostic(source, "FKF202");
        AssertToolchainNotContainsDiagnostic(source, "FKF200");
    }

    [Fact]
    public void ValueTypeToNullable_FKF202()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public int Age { get; set; } }
                public class Dst { public int? Age { get; set; } }
                [Forge] public static partial class F { public static partial Dst To(Src source); }
            }
            """;
        AssertToolchainContainsDiagnostic(source, "FKF202");
    }
}
