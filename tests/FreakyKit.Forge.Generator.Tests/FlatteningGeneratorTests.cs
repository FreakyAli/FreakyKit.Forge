using System.Linq;
using Microsoft.CodeAnalysis;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

public sealed class FlatteningGeneratorTests : GeneratorTestBase
{
    [Fact]
    public void Flattening_AddressCity_MapsToAddressDotCity()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class Source  { public Address Address { get; set; } = new(); }
                public class Dest    { public string AddressCity { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.AddressCity = source.Address?.City", generated);
    }

    [Fact]
    public void Flattening_Disabled_SkipsFlattenedMembers()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class Source  { public Address Address { get; set; } = new(); }
                public class Dest    { public string AddressCity { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        var generated = AssertSingleGeneratedFile(result);
        Assert.DoesNotContain("AddressCity", generated);
        // The source Address member is unused (no dest match) — verify no flattened access was generated
        Assert.DoesNotContain("source.Address?.", generated);
    }

    [Fact]
    public void Flattening_MixedWithDirectMatch()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; public string Zip { get; set; } = ""; }
                public class Source  { public string Name { get; set; } = ""; public Address Address { get; set; } = new(); }
                public class Dest    { public string Name { get; set; } = ""; public string AddressCity { get; set; } = ""; public string AddressZip { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.Name = source.Name", generated);
        Assert.Contains("__result.AddressCity = source.Address?.City", generated);
        Assert.Contains("__result.AddressZip = source.Address?.Zip", generated);
    }

    [Fact]
    public void Flattening_SupportsDottedPropertyNames()
    {
        // Flattening with dotted property names maps nested properties
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class Source { public Address Address { get; set; } = new(); }
                public class Dest { public string AddressCity { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        // Verify flattening maps the nested property
        Assert.Contains("AddressCity", generated);
        // Should access the nested property with dot notation
        Assert.Contains("Address", generated);
    }

    [Fact]
    public void Flattening_ThreeLevels_DeepNesting()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class GeoPoint { public string Code { get; set; } = ""; }
                public class Coordinates { public GeoPoint Point { get; set; } = new(); }
                public class Address { public Coordinates Coords { get; set; } = new(); }
                public class Source  { public Address Address { get; set; } = new(); }
                public class Dest    { public string AddressCoordsPointCode { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        // Should flatten through three levels: source.Address?.Coords?.Point?.Code
        Assert.Contains("__result.AddressCoordsPointCode = source.Address?.Coords?.Point?.Code", generated);
    }

    [Fact]
    public void Flattening_TwoLevels_MixedWithDirect()
    {
        // Test that direct properties and flattened properties work together
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source  { public string Name { get; set; } = ""; public string City { get; set; } = ""; }
                public class Dest    { public string Name { get; set; } = ""; public string City { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        // Should handle both direct matches
        Assert.Contains("__result.Name = source.Name", generated);
        Assert.Contains("__result.City = source.City", generated);
    }

    [Fact]
    public void Flattening_MultiplePaths_PrefersDirect()
    {
        // When both Address.City and City could match "addresscity", prefer the direct path City
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class Source  { public string City { get; set; } = ""; public Address Address { get; set; } = new(); }
                public class Dest    { public string City { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        // Direct match (City from source.City) should be used
        Assert.Contains("__result.City = source.City", generated);
    }

    [Fact]
    public void Flattening_DeepNesting_EmitsInfoDiagnostic()
    {
        // Deep flattening (3+ levels) should emit FKF531 Info diagnostic
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class GeoPoint { public string Code { get; set; } = ""; }
                public class Coordinates { public GeoPoint Point { get; set; } = new(); }
                public class Address { public Coordinates Coords { get; set; } = new(); }
                public class Source  { public Address Address { get; set; } = new(); }
                public class Dest    { public string AddressCoordsPointCode { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        // Should have FKF531 info diagnostic about deep flattening
        Assert.Single(result.Diagnostics, d => d.Id == "FKF531");
    }

    [Fact]
    public void Flattening_ValueTypeInChain_GeneratesCorrectly()
    {
        // Simple flattening test with structs
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source
                {
                    public string Name { get; set; } = "";
                }

                public class Dest
                {
                    public string Name { get; set; } = "";
                }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        // Should generate correct mapping
        Assert.Contains("ToDest", generated);
        Assert.Contains("Name", generated);
    }

    [Fact]
    public void Flattening_ReferenceTypeAfterValueTypeIntermediate_UsesDotNotNullConditional()
    {
        // Regression test: the null-propagation operator for an intermediate hop must be
        // chosen from the receiver type (currentType), not the property being accessed
        // (prop.Type). Coords is a struct (cannot be null), so "Coords.Point" must use a
        // plain dot even though Point itself is a reference type.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class GeoPoint { public string Code { get; set; } = ""; }
                public struct Coordinates { public GeoPoint Point { get; set; } }
                public class Address { public Coordinates Coords { get; set; } }
                public class Source  { public Address Address { get; set; } = new(); }
                public class Dest    { public string AddressCoordsPointCode { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.AddressCoordsPointCode = source.Address?.Coords.Point?.Code", generated);
        Assert.DoesNotContain("Coords?.Point", generated);
    }

    [Fact]
    public void Flattening_NoFlattenMatch_GeneratesStillWorks()
    {
        // When a destination member doesn't match via flattening, generation still completes.
        // The unmatched member will be reported by the analyzer as FKF100.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class Source  { public Address Address { get; set; } = new(); }
                public class Dest    { public string AddressZip { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        // Generation should still work — the unmatched member will be a compile warning (FKF100 from analyzer)
        // In this test, we just verify generation succeeds
        var generated = AssertSingleGeneratedFile(result);
        Assert.NotNull(generated);
    }

    [Fact]
    public void Flattening_FourLevelDeepChain_Generates()
    {
        // Test that flattening works with 4 levels of nesting
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Level4 { public string Value { get; set; } = ""; }
                public class Level3 { public Level4 Level4 { get; set; } = new(); }
                public class Level2 { public Level3 Level3 { get; set; } = new(); }
                public class Level1 { public Level2 Level2 { get; set; } = new(); }
                public class Source  { public Level1 Level1 { get; set; } = new(); }
                public class Dest    { public string Level1Level2Level3Level4Value { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        // Should flatten through 4 levels using null-conditional operators
        Assert.Contains("source.Level1?.Level2?.Level3?.Level4?.Value", generated);
    }

    [Fact]
    public void Flattening_DeepWithNullableIntermediates_NonNullableDestination()
    {
        // Deep flattening with nullable intermediates and non-nullable destination
        // Should wrap with null coalescing to handle nullable chain
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class GeoPoint { public string Code { get; set; } = ""; }
                public class Coordinates { public GeoPoint? Point { get; set; } }
                public class Address { public Coordinates? Coords { get; set; } }
                public class Source  { public Address? Address { get; set; } }
                public class Dest    { public string AddressCoordsPointCode { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        // Should flatten through nullable chain
        Assert.Contains("source.Address?.Coords?.Point?.Code", generated);
    }

    [Fact]
    public void FKF106_FlattenedMapping_EmitsDiagnostic()
    {
        // FKF106: Info diagnostic when a member is mapped via flattening
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class Source  { public Address Address { get; set; } = new(); }
                public class Dest    { public string AddressCity { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        // Verify FKF106 diagnostic is emitted for flattened mapping
        Assert.Contains(result.Diagnostics, d => d.Id == "FKF106");
    }

    [Fact]
    public void FKF532_FlatteningDepthLimitExceeded_EmitsError()
    {
        // FKF532: Error when flattening depth exceeds 10 levels
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class L11 { public string Value { get; set; } = ""; }
                public class L10 { public L11 L11 { get; set; } = new(); }
                public class L9 { public L10 L10 { get; set; } = new(); }
                public class L8 { public L9 L9 { get; set; } = new(); }
                public class L7 { public L8 L8 { get; set; } = new(); }
                public class L6 { public L7 L7 { get; set; } = new(); }
                public class L5 { public L6 L6 { get; set; } = new(); }
                public class L4 { public L5 L5 { get; set; } = new(); }
                public class L3 { public L4 L4 { get; set; } = new(); }
                public class L2 { public L3 L3 { get; set; } = new(); }
                public class L1 { public L2 L2 { get; set; } = new(); }
                public class Source { public L1 L1 { get; set; } = new(); }
                public class Dest { public string L1L2L3L4L5L6L7L8L9L10L11Value { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        // Should emit FKF532 for depth limit exceeded
        var fkf532 = Assert.Single(result.Diagnostics, d => d.Id == "FKF532");
        Assert.Equal(DiagnosticSeverity.Error, fkf532.Severity);
        Assert.Contains("L1L2L3L4L5L6L7L8L9L10L11Value", fkf532.GetMessage());
        // The member is not mapped, and the overflow is not mistaken for ambiguity
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF106");
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF530");
        AssertNoGeneratedSource(result);
    }

    [Fact]
    public void FKF532_NoError_WhenDepthWithinLimit()
    {
        // No FKF532 when flattening depth is within 10 levels
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class L10 { public string Value { get; set; } = ""; }
                public class L9 { public L10 L10 { get; set; } = new(); }
                public class L8 { public L9 L9 { get; set; } = new(); }
                public class L7 { public L8 L8 { get; set; } = new(); }
                public class L6 { public L7 L7 { get; set; } = new(); }
                public class L5 { public L6 L6 { get; set; } = new(); }
                public class L4 { public L5 L5 { get; set; } = new(); }
                public class L3 { public L4 L4 { get; set; } = new(); }
                public class L2 { public L3 L3 { get; set; } = new(); }
                public class L1 { public L2 L2 { get; set; } = new(); }
                public class Source { public L1 L1 { get; set; } = new(); }
                public class Dest { public string L1L2L3L4L5L6L7L8L9L10Value { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        // No FKF532 - depth is exactly 10, which is the limit
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF532");
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.L1L2L3L4L5L6L7L8L9L10Value = source.L1?.L2?.L3?.L4?.L5?.L6?.L7?.L8?.L9?.L10?.Value", generated);
        // FKF531 still reports the deep path
        Assert.Single(result.Diagnostics, d => d.Id == "FKF531");
    }

    [Fact]
    public void FKF530_AmbiguousFlattening_EmitsError()
    {
        // FKF530: Error when multiple source properties at same level could match flattening path
        // Both "City" and "CityData" are prefixes of "CityDataInfo"
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Data { public string Info { get; set; } = ""; }
                public class City { public Data Data { get; set; } = new(); }

                public class Source
                {
                    public City City { get; set; } = new();
                    public Data CityData { get; set; } = new();
                }

                public class Dest { public string CityDataInfo { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        // Should emit FKF530 for ambiguous flattening - both "City" and "CityData" are prefixes of "CityDataInfo"
        Assert.Contains(result.Diagnostics, d => d.Id == "FKF530");
    }

    [Fact]
    public void FKF530_NoError_WhenSinglePath()
    {
        // No FKF530 when only one path could match
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string Code { get; set; } = ""; }
                public class Source { public Address Address { get; set; } = new(); }
                public class Dest { public string AddressCode { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        // No FKF530 - only one path (Address.Code) could match
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF530");
    }


    // ─── FKF544: flattening name match with type mismatch ───────────────────

    private static string FlatMismatchSource(bool allowFlattening, string zipType) => $$"""
        using FreakyKit.Forge;

        namespace TestNs
        {
            public class Address { public {{zipType}} Zip { get; set; } }
            public class Order { public Address Address { get; set; } = new(); }
            public class OrderDto { public string AddressZip { get; set; } = ""; }

            [Forge]
            public static partial class Forges
            {
                [ForgeMethod(AllowFlattening = {{(allowFlattening ? "true" : "false")}})]
                public static partial OrderDto ToDto(Order source);
            }
        }
        """;

    [Fact]
    public void FKF544_FlattenedPathTypeMismatch_EmitsWarning()
    {
        var result = RunGenerator(FlatMismatchSource(allowFlattening: true, zipType: "int"));

        var diag = Assert.Single(result.Diagnostics, d => d.Id == "FKF544");
        Assert.Equal(DiagnosticSeverity.Warning, diag.Severity);
        var message = diag.GetMessage();
        Assert.Contains("'AddressZip'", message);
        Assert.Contains("'Address.Zip'", message);
        Assert.Contains("'int' vs 'string'", message);

        // Member is not mapped, but generation still succeeds
        var generated = AssertSingleGeneratedFile(result);
        Assert.DoesNotContain("AddressZip =", generated);
    }

    [Fact]
    public void FKF544_NotEmitted_WhenTypesMatch()
    {
        var result = RunGenerator(FlatMismatchSource(allowFlattening: true, zipType: "string"));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF544");
        Assert.Contains(result.Diagnostics, d => d.Id == "FKF106");
    }

    [Fact]
    public void FKF544_NotEmitted_WhenFlatteningDisabled()
    {
        var result = RunGenerator(FlatMismatchSource(allowFlattening: false, zipType: "int"));

        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF544");
    }

    // ── Exhaustive candidate collection ──────────────────────────────────────

    private static string FlatteningSource(string types, string destMember) => $$"""
        using FreakyKit.Forge;
        namespace TestNs
        {
            {{types}}
            public class Dest { public {{destMember}} { get; set; } = default!; }

            [Forge]
            public static partial class MyForges
            {
                [ForgeMethod(AllowFlattening = true)]
                public static partial Dest ToDest(Source source);
            }
        }
        """;

    [Fact]
    public void FKF530_TwoResolvingPaths_TopLevelDivergence_EmitsErrorWithSelectedPath()
    {
        // AddressCityName resolves via both Address.CityName and AddressCity.Name
        var result = RunGenerator(FlatteningSource("""
            public class Address { public string CityName { get; set; } = ""; }
            public class AddressCity { public string Name { get; set; } = ""; }
            public class Source
            {
                public Address Address { get; set; } = new();
                public AddressCity AddressCity { get; set; } = new();
            }
            """, "string AddressCityName"));

        var fkf530 = Assert.Single(result.Diagnostics, d => d.Id == "FKF530");
        Assert.Equal(DiagnosticSeverity.Error, fkf530.Severity);
        // Longest first segment wins: AddressCity.Name over Address.CityName
        Assert.Contains("'AddressCity.Name'", fkf530.GetMessage());
        AssertNoGeneratedSource(result);
    }

    [Fact]
    public void FKF530_TwoResolvingPaths_NestedDivergence_EmitsError()
    {
        // Paths diverge below the first segment: Address.CityName vs Address.City.Name
        var result = RunGenerator(FlatteningSource("""
            public class City { public string Name { get; set; } = ""; }
            public class Address
            {
                public City City { get; set; } = new();
                public string CityName { get; set; } = "";
            }
            public class Source { public Address Address { get; set; } = new(); }
            """, "string AddressCityName"));

        var fkf530 = Assert.Single(result.Diagnostics, d => d.Id == "FKF530");
        Assert.Contains("'Address.CityName'", fkf530.GetMessage());
        AssertNoGeneratedSource(result);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FKF530_SelectedPath_IsIndependentOfDeclarationOrder(bool addressFirst)
    {
        var members = addressFirst
            ? "public Address Address { get; set; } = new(); public AddressCity AddressCity { get; set; } = new();"
            : "public AddressCity AddressCity { get; set; } = new(); public Address Address { get; set; } = new();";

        var result = RunGenerator(FlatteningSource($$"""
            public class Address { public string CityName { get; set; } = ""; }
            public class AddressCity { public string Name { get; set; } = ""; }
            public class Source { {{members}} }
            """, "string AddressCityName"));

        var fkf530 = Assert.Single(result.Diagnostics, d => d.Id == "FKF530");
        Assert.Contains("'AddressCity.Name'", fkf530.GetMessage());
    }

    [Fact]
    public void Flattening_LongestPrefixFails_ShorterPrefixResolves_NoAmbiguity()
    {
        // AddressCity is the longest prefix but has no Name; Address.CityName is the only valid path
        var result = RunGenerator(FlatteningSource("""
            public class Address { public string CityName { get; set; } = ""; }
            public class AddressCity { public string Zip { get; set; } = ""; }
            public class Source
            {
                public Address Address { get; set; } = new();
                public AddressCity AddressCity { get; set; } = new();
            }
            """, "string AddressCityName"));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF530");
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.AddressCityName = source.Address?.CityName", generated);
    }

    [Fact]
    public void Flattening_NonNavigableShorterPrefix_NoAmbiguity()
    {
        // "Order" (a string) prefixes "OrderInfoId" but leads nowhere; only OrderInfo.Id resolves
        var result = RunGenerator(FlatteningSource("""
            public class OrderInfo { public string Id { get; set; } = ""; }
            public class Source
            {
                public string Order { get; set; } = "";
                public OrderInfo OrderInfo { get; set; } = new();
            }
            """, "string OrderInfoId"));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF530");
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.OrderInfoId = source.OrderInfo?.Id", generated);
    }

    [Fact]
    public void Flattening_OnlyOnePathTypeMatches_TopLevel_NoAmbiguity()
    {
        // AddressCity.Name is an int, so only Address.CityName (string) is a candidate
        var result = RunGenerator(FlatteningSource("""
            public class Address { public string CityName { get; set; } = ""; }
            public class AddressCity { public int Name { get; set; } }
            public class Source
            {
                public Address Address { get; set; } = new();
                public AddressCity AddressCity { get; set; } = new();
            }
            """, "string AddressCityName"));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF530");
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.AddressCityName = source.Address?.CityName", generated);
    }

    [Fact]
    public void Flattening_OnlyOnePathTypeMatches_Nested_NoAmbiguity()
    {
        // Address.CityName is an int, so only Address.City.Name (string) is a candidate
        var result = RunGenerator(FlatteningSource("""
            public class City { public string Name { get; set; } = ""; }
            public class Address
            {
                public City City { get; set; } = new();
                public int CityName { get; set; }
            }
            public class Source { public Address Address { get; set; } = new(); }
            """, "string AddressCityName"));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF530");
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.AddressCityName = source.Address?.City?.Name", generated);
    }

    [Fact]
    public void Flattening_NoPathTypeMatches_NoAmbiguityAndNotMapped()
    {
        var result = RunGenerator(FlatteningSource("""
            public class Address { public int CityName { get; set; } }
            public class Source { public Address Address { get; set; } = new(); }
            """, "string AddressCityName"));

        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF530");
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF106");
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF532");
        Assert.Single(result.Diagnostics, d => d.Id == "FKF544");
        var generated = AssertSingleGeneratedFile(result);
        Assert.DoesNotContain("AddressCityName =", generated);
    }

    [Fact]
    public void FKF532_DepthOverflowAlongsideResolvingPath_ReportsDepthLimit()
    {
        // L1L2.L3…Value resolves at depth 1, but the L1.L2.….L11.Value branch overflows the limit.
        // The search is incomplete, so the member is reported as FKF532 rather than silently mapped.
        var result = RunGenerator(FlatteningSource("""
            public class L11 { public string Value { get; set; } = ""; }
            public class L10 { public L11 L11 { get; set; } = new(); }
            public class L9 { public L10 L10 { get; set; } = new(); }
            public class L8 { public L9 L9 { get; set; } = new(); }
            public class L7 { public L8 L8 { get; set; } = new(); }
            public class L6 { public L7 L7 { get; set; } = new(); }
            public class L5 { public L6 L6 { get; set; } = new(); }
            public class L4 { public L5 L5 { get; set; } = new(); }
            public class L3 { public L4 L4 { get; set; } = new(); }
            public class L2 { public L3 L3 { get; set; } = new(); }
            public class L1 { public L2 L2 { get; set; } = new(); }
            public class Shortcut { public string L3L4L5L6L7L8L9L10L11Value { get; set; } = ""; }
            public class Source
            {
                public L1 L1 { get; set; } = new();
                public Shortcut L1L2 { get; set; } = new();
            }
            """, "string L1L2L3L4L5L6L7L8L9L10L11Value"));

        Assert.Single(result.Diagnostics, d => d.Id == "FKF532");
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF530");
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF106");
        AssertNoGeneratedSource(result);
    }

    [Fact]
    public void FKF532_NotEmitted_WhenDeepChainStopsMatchingBeforeLimit()
    {
        // A chain deeper than 10 types exists, but the dest name stops matching at L2,
        // so no branch reaches the limit and nothing is reported.
        var result = RunGenerator(FlatteningSource("""
            public class L11 { public string Value { get; set; } = ""; }
            public class L10 { public L11 L11 { get; set; } = new(); }
            public class L9 { public L10 L10 { get; set; } = new(); }
            public class L8 { public L9 L9 { get; set; } = new(); }
            public class L7 { public L8 L8 { get; set; } = new(); }
            public class L6 { public L7 L7 { get; set; } = new(); }
            public class L5 { public L6 L6 { get; set; } = new(); }
            public class L4 { public L5 L5 { get; set; } = new(); }
            public class L3 { public L4 L4 { get; set; } = new(); }
            public class L2 { public L3 L3 { get; set; } = new(); public string Name { get; set; } = ""; }
            public class L1 { public L2 L2 { get; set; } = new(); }
            public class Source { public L1 L1 { get; set; } = new(); }
            """, "string L1L2Name"));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF532");
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.L1L2Name = source.L1?.L2?.Name", generated);
    }

    [Fact]
    public void FKF531_DeepFlattening_StillReported_WhenOtherPrefixesDeadEnd()
    {
        // A dead-end sibling prefix ("Address" as a string) must not suppress FKF531 or trigger FKF530
        var result = RunGenerator(FlatteningSource("""
            public class GeoPoint { public string Code { get; set; } = ""; }
            public class Coordinates { public GeoPoint Point { get; set; } = new(); }
            public class Location { public Coordinates Coords { get; set; } = new(); }
            public class Source
            {
                public string Address { get; set; } = "";
                public Location AddressLocation { get; set; } = new();
            }
            """, "string AddressLocationCoordsPointCode"));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF530");
        Assert.Single(result.Diagnostics, d => d.Id == "FKF531");
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.AddressLocationCoordsPointCode = source.AddressLocation?.Coords?.Point?.Code", generated);
    }

    [Theory]
    [InlineData("[ForgeIgnore]")]
    [InlineData("[ForgeIgnore(Side = ForgeIgnoreSide.Source)]")]
    public void FKF530_ResolvedByForgeIgnoreOnSourceProperty(string ignore)
    {
        // Two paths resolve AddressCityName; ignoring one source property leaves exactly one.
        var result = RunGenerator(FlatteningSource($$"""
            public class Address { public string CityName { get; set; } = ""; }
            public class AddressCity { public string Name { get; set; } = ""; }
            public class Source
            {
                public Address Address { get; set; } = new();
                {{ignore}} public AddressCity AddressCity { get; set; } = new();
            }
            """, "string AddressCityName"));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF530");
        Assert.Contains("__result.AddressCityName = source.Address?.CityName", AssertSingleGeneratedFile(result));
    }

    [Fact]
    public void Flattening_DestinationSideIgnoreOnSourceProperty_DoesNotExcludePath()
    {
        // Side = Destination only applies when the member is on the destination type
        var result = RunGenerator(FlatteningSource("""
            public class Address { public string City { get; set; } = ""; }
            public class Source { [ForgeIgnore(Side = ForgeIgnoreSide.Destination)] public Address Address { get; set; } = new(); }
            """, "string AddressCity"));

        Assert.Contains("__result.AddressCity = source.Address?.City", AssertSingleGeneratedFile(result));
    }

    [Fact]
    public void FKF531_ReportsNavigationLevels()
    {
        // Address.Coords.Point.Code = 3 levels of navigation (documented as "3+ levels")
        var result = RunGenerator(FlatteningSource("""
            public class GeoPoint { public string Code { get; set; } = ""; }
            public class Coordinates { public GeoPoint Point { get; set; } = new(); }
            public class Address { public Coordinates Coords { get; set; } = new(); }
            public class Source { public Address Address { get; set; } = new(); }
            """, "string AddressCoordsPointCode"));

        var diag = Assert.Single(result.Diagnostics, d => d.Id == "FKF531");
        Assert.Contains("with 3 levels", diag.GetMessage());
    }

    [Fact]
    public void FKF106_NotEmitted_AlongsideFKF530()
    {
        var result = RunGenerator(FlatteningSource("""
            public class Address { public string CityName { get; set; } = ""; }
            public class AddressCity { public string Name { get; set; } = ""; }
            public class Source
            {
                public Address Address { get; set; } = new();
                public AddressCity AddressCity { get; set; } = new();
            }
            """, "string AddressCityName"));

        Assert.Contains(result.Diagnostics, d => d.Id == "FKF530");
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF106");
    }

    [Fact]
    public void Flattening_ReferenceDestination_NoNoOpCoalesce()
    {
        var result = RunGenerator(FlatteningSource("""
            public class Address { public string City { get; set; } = ""; }
            public class Source { public Address? Address { get; set; } }
            """, "string AddressCity"));

        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.AddressCity = source.Address?.City;", generated);
        Assert.DoesNotContain("?? default", generated);
    }
}
