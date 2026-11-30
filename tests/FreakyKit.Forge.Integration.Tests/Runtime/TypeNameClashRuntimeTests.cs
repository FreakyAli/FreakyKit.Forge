using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// Types with the same short name in different namespaces (entity `Data.Order` vs contract
/// `Contracts.Order`, v1/v2 API models). The generated code must name each one unambiguously.
/// </summary>
public sealed class TypeNameClashRuntimeTests : RuntimeScenarioTestBase
{
    private const string ClashingTypes = """
        namespace Shop.Data
        {
            public enum Status { Open, Closed }
            public class Line  { public string Sku { get; set; } = ""; }
            public class Order { public int Id { get; set; } public Status Status { get; set; } public Line? Main { get; set; } public System.Collections.Generic.List<Line> Lines { get; set; } = new(); }
        }
        namespace Shop.Contracts
        {
            public enum Status { Closed, Open }
            public class Line  { public string Sku { get; set; } = ""; }
            public class Order { public int Id { get; set; } public Status Status { get; set; } public Line? Main { get; set; } public System.Collections.Generic.List<Line> Lines { get; set; } = new(); }
        }
        """;

    private const string Run = """
                public static string Run()
                {
                    var src = new Shop.Data.Order { Id = 7, Status = Shop.Data.Status.Closed, Main = new() { Sku = "M" }, Lines = new() { new() { Sku = "A" }, new() { Sku = "B" } } };
                    var dto = Shop.Mapping.OrderForges.ToContract(src);
                    var viaExpr = Shop.Mapping.OrderForges.ToContractExpression.Compile()(src);
                    var text = string.Join(",", dto.Lines.ConvertAll(l => l.Sku));
                    return $"{dto.Id}|{dto.Status}|{dto.Main!.Sku}|{text}|{viaExpr.Status}|{viaExpr.Lines.Count}";
                }
        """;

    [Fact]
    public void SameShortNames_InDifferentNamespaces_MapCorrectly()
    {
        var result = RunScenario($$"""
            using FreakyKit.Forge;
            {{ClashingTypes}}
            namespace Shop.Mapping
            {
                using Data = Shop.Data;
                using Contracts = Shop.Contracts;

                [Forge]
                public static partial class OrderForges
                {
                    public static partial Contracts.Line ToContractLine(Data.Line source);

                    [ForgeMethod(AllowNestedForging = true, GenerateExpression = true, MappingStrategy = ForgeMapping.ByName)]
                    public static partial Contracts.Order ToContract(Data.Order source);
                }

                public static class Scenario
                {
            {{Run}}
                }
            }
            """);
        // ByName keeps "Closed" even though the enum values are in a different order
        Assert.Equal("7|Closed|M|A,B|Closed|2", result);
    }

    [Fact]
    public void ClashWithTypeInAnImportedNamespace_IsQualified()
    {
        // Only one Order is referenced, but the user's file imports a namespace with another Order.
        var result = RunScenario($$"""
            using FreakyKit.Forge;
            using Shop.Data;
            using Shop.Contracts;
            using DataOrder = Shop.Data.Order;
            {{ClashingTypes}}
            namespace Shop.Api
            {
                public class OrderView { public int Id { get; set; } }
            }
            namespace Shop.Mapping
            {
                [Forge]
                public static partial class ViewForges
                {
                    public static partial Shop.Api.OrderView ToView(DataOrder source);
                }

                public static class Scenario
                {
                    public static string Run() => ViewForges.ToView(new DataOrder { Id = 5 }).Id.ToString();
                }
            }
            """);
        Assert.Equal("5", result);
    }

    [Fact]
    public void NestedDtoTypes_AreQualified()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace Shop
            {
                public class Models
                {
                    public class Person    { public string Name { get; set; } = ""; public Address Home { get; set; } = new(); }
                    public class Address   { public string City { get; set; } = ""; }
                    public class PersonDto { public string Name { get; set; } = ""; public AddressDto? Home { get; set; } }
                    public class AddressDto { public string City { get; set; } = ""; }
                }

                [Forge]
                public static partial class PersonForges
                {
                    public static partial Models.AddressDto ToAddressDto(Models.Address source);
                    [ForgeMethod(AllowNestedForging = true, GenerateExpression = true)]
                    public static partial Models.PersonDto ToDto(Models.Person source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var p = new Models.Person { Name = "Kim", Home = new() { City = "Seoul" } };
                        return $"{PersonForges.ToDto(p).Home!.City}|{PersonForges.ToDtoExpression.Compile()(p).Home!.City}";
                    }
                }
            }
            """);
        Assert.Equal("Seoul|Seoul", result);
    }
}
