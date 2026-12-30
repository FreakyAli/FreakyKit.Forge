using Xunit;

namespace FreakyKit.Forge.Analyzers.Tests;

/// <summary>
/// The analyzer takes the constructor the generator will call from the shared
/// ForgeMatching.SelectConstructor, so members set through that constructor aren't reported as read-only
/// or unmapped. Construction diagnostics (FKF500–FKF503) are generator-owned.
/// </summary>
public sealed class SharedConstructorSelectionTests : AnalyzerTestBase
{
    [Fact]
    public void InternalConstructorBindsGetOnlyMember_NoFKF107()
    {
        // The analyzer used to consider only public constructors, so it reported Name as a read-only member
        // the generator skips — but the generator passes it to the internal constructor.
        AssertToolchainNotContainsDiagnostic("""
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; }
                public class Dst
                {
                    internal Dst(string name) { Name = name; }
                    public string Name { get; }
                }
                [Forge] public static partial class F { public static partial Dst To(Src source); }
            }
            """, "FKF107");
    }

    [Fact]
    public void ArrayConstructorParameterBindsGetOnlyMember_NoFKF107()
    {
        AssertToolchainNotContainsDiagnostic("""
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public int[] Values { get; set; } = new int[0]; }
                public class Dst
                {
                    public Dst(int[] values) { Values = values; }
                    public int[] Values { get; }
                }
                [Forge] public static partial class F { public static partial Dst To(Src source); }
            }
            """, "FKF107");
    }

    [Fact]
    public void GetOnlyMemberNotBoundByConstructor_FKF107()
    {
        // Parameterless constructor wins, so the get-only Name is never set.
        AssertToolchainContainsDiagnostic("""
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; }
                public class Dst
                {
                    public Dst() { }
                    public Dst(string name) { Name = name; }
                    public string Name { get; }
                }
                [Forge] public static partial class F { public static partial Dst To(Src source); }
            }
            """, "FKF107");
    }

    [Fact]
    public void AbstractDestination_FKF503ReportedOnce_NoFKF502()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Src { public string Name { get; set; } = ""; }
                public abstract class Dst { public string Name { get; set; } = ""; }
                [Forge] public static partial class F { public static partial Dst To(Src source); }
            }
            """;
        var diagnostics = GetToolchainDiagnostics(source);
        Assert.Single(diagnostics, d => d.Id == "FKF503");
        Assert.DoesNotContain(diagnostics, d => d.Id == "FKF502");
    }
}
