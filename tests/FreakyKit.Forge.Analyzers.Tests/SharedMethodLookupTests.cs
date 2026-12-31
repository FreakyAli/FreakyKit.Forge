using Xunit;

namespace FreakyKit.Forge.Analyzers.Tests;

/// <summary>
/// The analyzer and the generator look up converters and nested forge methods through the same shared
/// functions (ForgeMatching.FindConverter / FindNestedForge), including [ForgeUses] classes. FKF300 must
/// fire exactly when the generator skips a member because nested forging is disabled.
/// </summary>
public sealed class SharedMethodLookupTests : AnalyzerTestBase
{
    [Fact]
    public void FKF300_NestedForgeOnForgeUsesClass_NestedDisabled_Reported()
    {
        // Previously the analyzer only searched the forge class itself: no FKF300, and the generator
        // skipped the member without a diagnostic.
        AssertToolchainContainsDiagnostic("""
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Person { public Address Home { get; set; } = new(); }
                public class PersonDto { public AddressDto Home { get; set; } = new(); }

                [Forge]
                public static partial class AddressForges { public static partial AddressDto ToDto(Address source); }

                [Forge]
                [ForgeUses(typeof(AddressForges))]
                public static partial class PersonForges { public static partial PersonDto ToDto(Person source); }
            }
            """, "FKF300");
    }

    [Fact]
    public void FKF300_NestedForgeOnForgeUsesClass_NestedEnabled_NotReported()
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
                public static partial class AddressForges { public static partial AddressDto ToDto(Address source); }

                [Forge]
                [ForgeUses(typeof(AddressForges))]
                public static partial class PersonForges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial PersonDto ToDto(Person source);
                }
            }
            """;
        AssertToolchainNotContainsDiagnostic(source, "FKF300");
        AssertToolchainNotContainsDiagnostic(source, "FKF200");
    }

    [Fact]
    public void FKF300_ConverterOnForgeUsesClassHandlesMember_NotReported()
    {
        // The converter wins over the local nested forge method (the generator tries converters first), so
        // nested forging being disabled doesn't matter.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Person { public Address Home { get; set; } = new(); }
                public class PersonDto { public AddressDto Home { get; set; } = new(); }

                [Forge]
                public static partial class Converters
                {
                    [ForgeConverter]
                    public static AddressDto Convert(Address a) => new AddressDto { City = a.City };
                }

                [Forge]
                [ForgeUses(typeof(Converters))]
                public static partial class PersonForges
                {
                    public static partial PersonDto ToDto(Person source);
                    public static partial AddressDto ToAddressDto(Address source);
                }
            }
            """;
        AssertToolchainNotContainsDiagnostic(source, "FKF300");
        AssertToolchainContainsDiagnostic(source, "FKF220");
    }

    [Fact]
    public void PrivateNestedForgeOnForgeUsesClass_NotUsed_FKF200()
    {
        // Generated code in PersonForges can't call a private method of AddressForges (was CS0122).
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
        AssertToolchainContainsDiagnostic(source, "FKF200");
        AssertToolchainNotContainsDiagnostic(source, "FKF300");
    }
}
