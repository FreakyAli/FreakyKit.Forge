using Xunit;

namespace FreakyKit.Forge.Analyzers.Tests;

/// <summary>
/// Tests for enum-to-enum mapping behavior in the analyzer.
/// Verifies that FKF200 is not emitted for enum-to-enum pairs,
/// and is still emitted for enum-to-non-enum and non-enum-to-enum.
/// </summary>
public sealed class EnumMappingTests : AnalyzerTestBase
{
    [Fact]
    public void EnumToEnum_NoFKF200()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public enum SourceStatus { Active, Inactive }
                public enum DestStatus   { Active, Inactive }
                public class Source { public SourceStatus Status { get; set; } }
                public class Dest   { public DestStatus   Status { get; set; } }

                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """;
        AssertToolchainNotContainsDiagnostic(source, "FKF200");
    }

    [Fact]
    public void EnumToString_IsMapped_NotFKF200()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public enum SourceStatus { Active, Inactive }
                public class Source { public SourceStatus Status { get; set; } }
                public class Dest   { public string       Status { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """;
        // Enum → string is supported by the generator (FKF230). The analyzer used to report a false
        // FKF200 error here; FKF200 is now generator-owned, so the toolchain reports only FKF230.
        AssertToolchainNotContainsDiagnostic(source, "FKF200");
        AssertToolchainContainsDiagnostic(source, "FKF230");
    }

    [Fact]
    public void NonEnumToEnum_StillFKF200()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public enum DestStatus { Active, Inactive }
                public class Source { public int        Status { get; set; } }
                public class Dest   { public DestStatus Status { get; set; } }

                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);
                }
            }
            """;
        AssertToolchainContainsDiagnostic(source, "FKF200");
    }
}
