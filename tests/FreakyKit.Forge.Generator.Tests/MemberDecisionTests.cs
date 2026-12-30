using System.Linq;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

/// <summary>
/// Per-member decisions through the shared ForgeMatching.DecideMember / ClassifyPair: collections and
/// dictionaries whose elements need a disabled nested forge method, nullable-annotation-only differences,
/// destination properties with an inaccessible setter, and members a [ForgeIncludes] profile assigns that the
/// consuming method can't map itself.
/// </summary>
public sealed class MemberDecisionTests : GeneratorTestBase
{
    [Fact]
    public void CollectionElementNeedsNestedForge_NestedDisabled_SkippedWithoutFKF200()
    {
        // Same as a plain member that needs a disabled nested forge method: skipped (the analyzer reports FKF300),
        // not an incompatible-types error that blocks the whole class.
        const string source = """
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Order { public int Id { get; set; } }
                public class OrderDto { public int Id { get; set; } }
                public class Src { public string Name { get; set; } = ""; public List<Order> Orders { get; set; } = new(); }
                public class Dst { public string Name { get; set; } = ""; public List<OrderDto> Orders { get; set; } = new(); }
                [Forge] public static partial class F
                {
                    public static partial OrderDto ToOrder(Order source);
                    public static partial Dst To(Src source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF200");
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.Name = source.Name;", generated);
        Assert.DoesNotContain("__result.Orders", generated);
    }

    [Fact]
    public void DictionaryValueNeedsNestedForge_NestedDisabled_SkippedWithoutFKF200()
    {
        const string source = """
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Order { public int Id { get; set; } }
                public class OrderDto { public int Id { get; set; } }
                public class Src { public string Name { get; set; } = ""; public Dictionary<string, Order> Orders { get; set; } = new(); }
                public class Dst { public string Name { get; set; } = ""; public Dictionary<string, OrderDto> Orders { get; set; } = new(); }
                [Forge] public static partial class F
                {
                    public static partial OrderDto ToOrder(Order source);
                    public static partial Dst To(Src source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF200");
        var generated = AssertSingleGeneratedFile(result);
        Assert.DoesNotContain("__result.Orders", generated);
    }

    [Fact]
    public void CollectionElementNeedsNestedForge_NestedEnabled_Mapped()
    {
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
                    public static partial OrderDto ToOrder(Order source);
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial Dst To(Src source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("ToOrder", generated.Substring(generated.IndexOf("__result.Orders")));
    }

    [Fact]
    public void NullableAnnotationOnlyCollectionDifference_CopiedLikeSameType()
    {
        // List<string?> → List<string> is the same type for matching (TypeIdentity): same code as List<string> → List<string>.
        const string source = """
            #nullable enable
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public List<string?> Tags { get; set; } = new(); public List<string> Same { get; set; } = new(); }
                public class Dst { public List<string> Tags { get; set; } = new(); public List<string> Same { get; set; } = new(); }
                [Forge] public static partial class F { public static partial Dst To(Src source); }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.Tags = source.Tags != null ? new List<string>(source.Tags) : null;", generated);
        Assert.Contains("__result.Same = source.Same != null ? new List<string>(source.Same) : null;", generated);
    }

    [Fact]
    public void PrivateSetter_SkippedInCreateAndUpdate()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; public int Id { get; set; } }
                public class Dst { public string Name { get; private set; } = ""; public int Id { get; set; } }
                [Forge] public static partial class F
                {
                    public static partial Dst To(Src source);
                    public static partial void Update(Src source, Dst dest);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.Id = source.Id;", generated);
        Assert.Contains("dest.Id = source.Id;", generated);
        Assert.DoesNotContain(".Name =", generated);
    }

    [Fact]
    public void PrivateSetter_DerivedMemberStillClaimsItsKey()
    {
        // The derived `new` property with a private setter claims the key "name", so the base property it hides is
        // not mapped in its place.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; public int Id { get; set; } }
                public class DstBase { public string Name { get; set; } = ""; }
                public class Dst : DstBase { public new string Name { get; private set; } = ""; public int Id { get; set; } }
                [Forge] public static partial class F { public static partial Dst To(Src source); }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.DoesNotContain(".Name =", generated);
    }

    [Fact]
    public void DictionaryToObject_PrivateSetter_ReportsFKF703()
    {
        // Used to be dropped without a diagnostic
        const string source = """
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Dst { public string Name { get; private set; } = ""; public int Id { get; set; } }
                [Forge] public static partial class F { public static partial Dst FromDict(Dictionary<string, object> source); }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        Assert.Contains(result.Diagnostics, d => d.Id == "FKF703" && d.GetMessage().Contains("'Name'"));
        var generated = AssertSingleGeneratedFile(result);
        Assert.DoesNotContain(".Name =", generated);
    }

    [Fact]
    public void DictionaryToObject_ReturnNull_PrivateSetter_NoFKF702()
    {
        // FKF702 is about members the dictionary sets; a member it can't set is FKF703 only
        const string source = """
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Dst { public int Count { get; private set; } public string? Name { get; set; } }
                [Forge] public static partial class F
                {
                    [ForgeDictionary(MissingKey = MissingKeyPolicy.ReturnNull)]
                    public static partial Dst FromDict(Dictionary<string, object> source);
                }
            }
            """;

        var result = RunGenerator(source);
        Assert.Contains(result.Diagnostics, d => d.Id == "FKF703");
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF702" && d.GetMessage().Contains("'Count'"));
    }

    [Fact]
    public void ProfileAssignsNestedMember_ConsumingMethodCantMapIt_MergedWithoutFKF200()
    {
        // The consuming class has no Address → AddressDto method; the profile does and assigns Home. That used to
        // be FKF200 (an error) in the consuming method, so nothing was generated for it.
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
                public static partial class F { public static partial Dst To(Src source); }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF200");
        var generated = AssertGeneratedFiles(result, 2);
        Assert.Contains("__result.Home = source.Home != null ? global::TestNs.BaseForges.ToAddress(source.Home) : null;", generated);
    }

    [Fact]
    public void ProfileAssignsNestedMember_ConsumingConstructorBindsOtherMembers_Merged()
    {
        // A parameterized consuming constructor only keeps the profile from assigning the members it sets (FKF540);
        // Home still comes from the profile.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class SrcBase { public Address Home { get; set; } = new(); }
                public class Src : SrcBase { public int Id { get; set; } public string Tag { get; set; } = ""; }
                public class DstBase { public AddressDto Home { get; set; } = new(); }
                public class Dst : DstBase
                {
                    public Dst(string tag) { Tag = tag; }
                    public string Tag { get; }
                    public int Id { get; set; }
                }
                [Forge] public static partial class BaseForges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial DstBase ToBase(SrcBase source);
                    public static partial AddressDto ToAddress(Address source);
                }
                [Forge, ForgeIncludes(typeof(BaseForges))]
                public static partial class F { public static partial Dst To(Src source); }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertGeneratedFiles(result, 2);
        Assert.Contains("new Dst(source.Tag)", generated);
        Assert.Contains("global::TestNs.BaseForges.ToAddress(source.Home)", generated);
    }
}
