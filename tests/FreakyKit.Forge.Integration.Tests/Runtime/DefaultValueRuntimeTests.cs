using System.Globalization;
using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// [ForgeMap(DefaultValue = ...)] literals: enum members other than 0, and numeric literals generated
/// on a machine whose culture uses ',' as the decimal separator.
/// </summary>
public sealed class DefaultValueRuntimeTests : RuntimeScenarioTestBase
{
    [Fact]
    public void StringToEnum_NonZeroEnumDefault()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public enum OrderStatus { Unknown, Placed, Shipped }
                public class Dto   { public string Status { get; set; } = ""; }
                public class Order { [ForgeMap("Status", DefaultValue = OrderStatus.Shipped)] public OrderStatus Status { get; set; } }

                [Forge] public static partial class F { public static partial Order FromDto(Dto source); }

                public static class Scenario
                {
                    public static string Run() => $"{F.FromDto(new Dto { Status = "bad" }).Status}|{F.FromDto(new Dto { Status = "Placed" }).Status}";
                }
            }
            """);
        Assert.Equal("Shipped|Placed", result);
    }

    [Fact]
    public void NullableEnum_NonZeroEnumDefault_SameNameAsProperty()
    {
        // The enum type and the property are both called Level. (Inside Src, `Level.High` binds to the
        // property, so the attribute argument is written S.Level.High.) The generated literal must name the type.
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public enum Level { Low, Mid, High }
                public class Src { [ForgeMap("Level", DefaultValue = S.Level.High)] public Level? Level { get; set; } }
                public class Dst { public Level Level { get; set; } }

                [Forge] public static partial class F { public static partial Dst To(Src source); }

                public static class Scenario
                {
                    public static string Run() => $"{F.To(new Src { Level = null }).Level}|{F.To(new Src { Level = Level.Mid }).Level}";
                }
            }
            """);
        Assert.Equal("High|Mid", result);
    }

    [Fact]
    public void NumericDefault_GeneratedUnderCommaDecimalCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            var result = RunScenario("""
                using FreakyKit.Forge;
                namespace S
                {
                    public class Src { [ForgeMap("Ratio", DefaultValue = 1.5)] public double? Ratio { get; set; } }
                    public class Dst { public double Ratio { get; set; } }

                    [Forge] public static partial class F { public static partial Dst To(Src source); }

                    public static class Scenario
                    {
                        public static string Run() => F.To(new Src { Ratio = null }).Ratio.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    }
                }
                """);
            Assert.Equal("1.5", result);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
