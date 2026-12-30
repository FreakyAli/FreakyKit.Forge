using System.Linq;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

/// <summary>
/// A forge-shaped partial declaration with a hand-written implementation part is never generated: a second body
/// would fail with CS0757. The analyzer reports FKF022 (implicit mode) or FKF020 (with [ForgeMethod]).
/// </summary>
public sealed class HandWrittenImplementationTests : GeneratorTestBase
{
    [Fact]
    public void ImplicitMode_HandWrittenMethod_NotGenerated()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; }
                public class Dst { public string Name { get; set; } = ""; }
                public class Other { public string Label { get; set; } = ""; }
                [Forge] public static partial class F
                {
                    public static partial Dst To(Src source);
                    public static partial Other ToOther(Src source);
                    public static partial Other ToOther(Src source) => new Other { Label = source.Name.ToUpper() };
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("public static partial Dst To(Src source)", generated);
        Assert.DoesNotContain("ToOther", generated);
    }

    [Fact]
    public void ForgeMethodAttribute_HandWrittenMethod_NotGenerated()
    {
        // FKF020 comes from the analyzer; the generator must not add a second body (CS0757)
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; }
                public class Dst { public string Name { get; set; } = ""; }
                [Forge] public static partial class F
                {
                    [ForgeMethod] public static partial Dst To(Src source);
                    public static partial Dst To(Src source) => new Dst { Name = source.Name };
                    public static partial Dst Copy(Dst source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.DoesNotContain(" To(", generated);
        Assert.Contains("Copy(Dst source)", generated);
    }

    [Fact]
    public void ExplicitMode_ForgeMethodWithHandWrittenImplementation_NotGenerated()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; }
                public class Dst { public string Name { get; set; } = ""; }
                [Forge(Mode = ForgeMode.Explicit)] public static partial class F
                {
                    [ForgeMethod] public static partial Dst To(Src source);
                    public static partial Dst To(Src source) => new Dst { Name = source.Name };
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        Assert.DoesNotContain(result.RunResult.GeneratedTrees, t => t.GetText().ToString().Contains(" To("));
    }

    [Fact]
    public void HandWrittenMethod_UsedAsNestedForge()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Src { public Address Home { get; set; } = new(); }
                public class Dst { public AddressDto Home { get; set; } = new(); }
                [Forge] public static partial class F
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial Dst To(Src source);
                    public static partial AddressDto ToAddress(Address source);
                    public static partial AddressDto ToAddress(Address source) => new AddressDto { City = source.City.Trim() };
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.Home = source.Home != null ? ToAddress(source.Home) : null;", generated);
        Assert.DoesNotContain("partial AddressDto ToAddress", generated);
    }

    [Fact]
    public void HandWrittenNestedMethod_ExpressionMode_FKF506SaysImplementedByHand()
    {
        // The expression tree can't inline a body Forge didn't generate; the member is left out of the expression
        // (FKF506 with the right reason) and still mapped by the imperative method.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Src { public string Name { get; set; } = ""; public Address Home { get; set; } = new(); }
                public class Dst { public string Name { get; set; } = ""; public AddressDto Home { get; set; } = new(); }
                [Forge] public static partial class F
                {
                    [ForgeMethod(AllowNestedForging = true, GenerateExpression = true)]
                    public static partial Dst To(Src source);
                    public static partial AddressDto ToAddress(Address source);
                    public static partial AddressDto ToAddress(Address source) => new AddressDto { City = source.City };
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var fkf506 = Assert.Single(result.Diagnostics, d => d.Id == "FKF506");
        Assert.Contains("implemented by hand", fkf506.GetMessage());
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.Home = source.Home != null ? ToAddress(source.Home) : null;", generated);
    }

    [Fact]
    public void HandWrittenMethod_NotAnOverloadOfGeneratedMethod()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class A { public string Name { get; set; } = ""; }
                public class B { public string Name { get; set; } = ""; }
                public class Dst { public string Name { get; set; } = ""; }
                [Forge] public static partial class F
                {
                    public static partial Dst Map(A source);
                    public static partial Dst Map(B source);
                    public static partial Dst Map(B source) => new Dst { Name = source.Name };
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF030");
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("public static partial Dst Map(A source)", generated);
        Assert.DoesNotContain("Map(B source)", generated);
    }

    [Fact]
    public void HandWrittenProfileMethod_NotInherited()
    {
        // The profile's only compatible method is implemented by hand: nothing to inherit (FKF536)
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class SrcBase { public int Id { get; set; } }
                public class Src : SrcBase { public string Name { get; set; } = ""; }
                public class DstBase { public int Id { get; set; } }
                public class Dst : DstBase { public string Name { get; set; } = ""; }
                [Forge] public static partial class BaseForges
                {
                    public static partial DstBase ToBase(SrcBase source);
                    public static partial DstBase ToBase(SrcBase source) => new DstBase { Id = source.Id + 1000 };
                }
                [Forge, ForgeIncludes(typeof(BaseForges))]
                public static partial class F { public static partial Dst To(Src source); }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        Assert.Contains(result.Diagnostics, d => d.Id == "FKF536");
        var generated = result.RunResult.GeneratedTrees
            .Select(t => t.GetText().ToString())
            .Single(t => t.Contains("partial class F"));
        Assert.DoesNotContain("1000", generated);
        Assert.Contains("__result.Id = source.Id;", generated);   // mapped locally, not inherited
    }

    [Fact]
    public void HandWrittenHook_StillCalled()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; }
                public class Dst { public string Name { get; set; } = ""; }
                [Forge] public static partial class F
                {
                    public static partial Dst To(Src source);
                    static partial void OnAfterTo(Src source, Dst result);
                    static partial void OnAfterTo(Src source, Dst result) => result.Name += "!";
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("OnAfterTo(source, __result);", generated);
    }
}
