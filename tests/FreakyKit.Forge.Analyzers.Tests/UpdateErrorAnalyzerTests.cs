using Microsoft.CodeAnalysis;
using Xunit;

namespace FreakyKit.Forge.Analyzers.Tests;

/// <summary>
/// Tests for FKF041 — Update destination has no settable members.
/// </summary>
public sealed class UpdateErrorAnalyzerTests : AnalyzerTestBase
{
    [Fact]
    public void FKF041_DestHasNoSettableMembers_EmitsError()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest
                {
                    public string Name { get; }
                    public Dest(string name) { Name = name; }
                }

                [Forge]
                public static partial class MyForges
                {
                    public static partial void Update(Source source, Dest existing);
                }
            }
            """;

        AssertToolchainContainsDiagnostic(source, "FKF041");
        AssertToolchainDiagnosticSeverity(source, "FKF041", DiagnosticSeverity.Error);
    }

    [Fact]
    public void FKF041_DestHasSettableMembers_NoError()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    public static partial void Update(Source source, Dest existing);
                }
            }
            """;

        AssertToolchainNotContainsDiagnostic(source, "FKF041");
    }

    [Fact]
    public void FKF041_DestHasMixedMembers_NoError()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source
                {
                    public string Name { get; set; } = "";
                    public int Age { get; set; }
                }
                public class Dest
                {
                    public string Name { get; set; } = "";
                    public int Age { get; }
                }

                [Forge]
                public static partial class MyForges
                {
                    public static partial void Update(Source source, Dest existing);
                }
            }
            """;

        // At least one settable member (Name), so no FKF041
        AssertToolchainNotContainsDiagnostic(source, "FKF041");
    }

    [Fact]
    public void FKF041_CreateShape_NeverEmitted()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest
                {
                    public string Name { get; }
                    public Dest(string name) { Name = name; }
                }

                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        // FKF041 only applies to update shape, not create shape
        AssertToolchainNotContainsDiagnostic(source, "FKF041");
    }

    [Fact]
    public void FKF041_DestHasOnlyReadonlyFields_EmitsError()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name = ""; }
                public class Dest   { public readonly string Name = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(ShouldIncludeFields = true)]
                    public static partial void Update(Source source, Dest existing);
                }
            }
            """;

        AssertToolchainContainsDiagnostic(source, "FKF041");
    }

    [Fact]
    public void FKF041_DestHasOnlyConstFields_EmitsError()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name = ""; }
                public class Dest   { public const string Name = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(ShouldIncludeFields = true)]
                    public static partial void Update(Source source, Dest existing);
                }
            }
            """;

        AssertToolchainContainsDiagnostic(source, "FKF041");
    }

    [Fact]
    public void FKF041_DestHasWritableField_NoError()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name = ""; }
                public class Dest   { public string Name = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(ShouldIncludeFields = true)]
                    public static partial void Update(Source source, Dest existing);
                }
            }
            """;

        AssertToolchainNotContainsDiagnostic(source, "FKF041");
    }

    [Fact]
    public void FKF041_DestHasOnlyInitOnlyProperties_EmitsError()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest   { public string Name { get; init; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    public static partial void Update(Source source, Dest existing);
                }
            }
            """;

        AssertToolchainContainsDiagnostic(source, "FKF041");
    }

    [Fact]
    public void FKF041_DestHasMixedInitAndSettable_NoError()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source
                {
                    public string Name { get; set; } = "";
                    public int Age { get; set; }
                }
                public class Dest
                {
                    public string Name { get; init; } = "";
                    public int Age { get; set; }
                }

                [Forge]
                public static partial class MyForges
                {
                    public static partial void Update(Source source, Dest existing);
                }
            }
            """;

        AssertToolchainNotContainsDiagnostic(source, "FKF041");
    }
}
