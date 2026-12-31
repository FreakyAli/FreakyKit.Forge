using System.Linq;
using Xunit;

namespace FreakyKit.Forge.Analyzers.Tests;

/// <summary>
/// The analyzer and the generator collect members through the same shared function
/// (ForgeMatching.CollectMembers). These tests pin the collection rules that decide which diagnostic a
/// member gets: per-member diagnostics only for members declared on the type itself, [ForgeIgnore]
/// checked before getter readability, FKF109 independent of the ignore side, and the FKF041 bail-out
/// seeing inherited settable members.
/// </summary>
public sealed class SharedMemberCollectionTests : AnalyzerTestBase
{
    [Fact]
    public void FKF102_IgnoredMemberDeclaredOnType_Reported() =>
        AssertToolchainContainsDiagnostic("""
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; [ForgeIgnore] public string Secret { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class MyForges { public static partial Dest ToDest(Source source); }
            }
            """, "FKF102");

    [Fact]
    public void FKF102_IgnoredMemberInherited_NotReportedAndStillExcluded()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class SourceBase { [ForgeIgnore] public string Secret { get; set; } = ""; }
                public class Source : SourceBase { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class MyForges { public static partial Dest ToDest(Source source); }
            }
            """;
        var diagnostics = GetToolchainDiagnostics(source);
        Assert.DoesNotContain(diagnostics, d => d.Id == "FKF102");
        // Excluded, so it isn't reported as an unused source member either
        Assert.DoesNotContain(diagnostics, d => d.Id == "FKF101");
    }

    [Fact]
    public void FKF105_DuplicateKeyFromInheritedMember_NotReported()
    {
        // The derived Name claims the key "name" first; the base member renamed to "Name" is hidden.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class SourceBase { [ForgeMap("Name")] public string FullName { get; set; } = ""; }
                public class Source : SourceBase { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class MyForges { public static partial Dest ToDest(Source source); }
            }
            """;
        AssertToolchainNotContainsDiagnostic(source, "FKF105");
    }

    [Fact]
    public void FKF105_DuplicateKeyDeclaredOnType_Reported() =>
        AssertToolchainContainsDiagnostic("""
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source
                {
                    public string Name { get; set; } = "";
                    [ForgeMap("Name")] public string FullName { get; set; } = "";
                }
                public class Dest { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class MyForges { public static partial Dest ToDest(Source source); }
            }
            """, "FKF105");

    [Fact]
    public void IgnoredWriteOnlySourceMember_IsFKF102_NotFKF108()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source
                {
                    public string Name { get; set; } = "";
                    [ForgeIgnore] public string Secret { set { } }
                }
                public class Dest { public string Name { get; set; } = ""; public string Secret { get; set; } = ""; }
                [Forge]
                public static partial class MyForges { public static partial Dest ToDest(Source source); }
            }
            """;
        var diagnostics = GetToolchainDiagnostics(source);
        Assert.Contains(diagnostics, d => d.Id == "FKF102");
        Assert.DoesNotContain(diagnostics, d => d.Id == "FKF108");
    }

    [Fact]
    public void FKF109_ForgeIgnoreOfOtherSidePlusForgeMap_StillReported()
    {
        // [ForgeIgnore(Side = Destination)] doesn't apply on the source side, but the attribute pair conflicts.
        AssertToolchainContainsDiagnostic("""
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source
                {
                    [ForgeIgnore(Side = ForgeIgnoreSide.Destination)]
                    [ForgeMap("Name")]
                    public string FullName { get; set; } = "";
                }
                public class Dest { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class MyForges { public static partial Dest ToDest(Source source); }
            }
            """, "FKF109");
    }

    [Fact]
    public void FKF041_OnlySettableMemberInherited_NotReported()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; public int Id { get; set; } }
                public class DestBase { public string Name { get; set; } = ""; }
                public class Dest : DestBase { public int Id { get; } }
                [Forge]
                public static partial class MyForges { public static partial void Update(Source source, Dest dest); }
            }
            """;
        var diagnostics = GetToolchainDiagnostics(source);
        Assert.DoesNotContain(diagnostics, d => d.Id == "FKF041");
        // Analysis continues past the bail-out: the get-only Id is reported as read-only
        Assert.Contains(diagnostics, d => d.Id == "FKF107");
    }
}
