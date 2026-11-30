using Xunit;

namespace FreakyKit.Forge.Analyzers.Tests;

public sealed class FlatteningTests : AnalyzerTestBase
{
    [Fact]
    public void Flattening_Enabled_SuppressesFKF100()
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

        AssertNotContainsDiagnostic(source, "FKF100");
    }

    [Fact]
    public void Flattening_Disabled_EmitsFKF100()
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

        AssertContainsDiagnostic(source, "FKF100");
    }

    [Fact]
    public void Flattening_NoMatchingNested_StillEmitsFKF100()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class Source  { public Address Address { get; set; } = new(); }
                public class Dest    { public string AddressZipCode { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        // "AddressZipCode" can't be flattened because Address has no "ZipCode" property
        AssertContainsDiagnostic(source, "FKF100");
    }

    [Fact]
    public void Flattening_ThroughInaccessibleGetter_EmitsFKF100()
    {
        // Address's getter is protected, so the generated code can't read source.Address: not flattened.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class Source  { public Address Address { protected get; set; } = new(); }
                public class Dest    { public string AddressCity { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        AssertContainsDiagnostic(source, "FKF100");
    }

    [Fact]
    public void Flattening_ThroughRenamedSourceMember_DoesNotReportItUnused()
    {
        // Address is keyed "home" by [ForgeMap]; flattening AddressCity reads it, so no FKF101 for it.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class Source  { [ForgeMap("Home")] public Address Address { get; set; } = new(); }
                public class Dest    { public string AddressCity { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        AssertNotContainsDiagnostic(source, "FKF100");
        AssertNotContainsDiagnostic(source, "FKF101");
    }

    [Fact]
    public void Flattening_DoesNotMatchARenamedMemberByItsOwnName()
    {
        // [ForgeMap("Title")] moves source.Name to Title. A single segment isn't a flattening path, so dest
        // Name stays unmapped (FKF100) instead of silently reading source.Name.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Source { [ForgeMap("Title")] public string Name { get; set; } = ""; }
                public class Dest   { public string Title { get; set; } = ""; public string Name { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }
            }
            """;

        var fkf100 = Assert.Single(GetAnalyzerDiagnostics(source), d => d.Id == "FKF100");
        Assert.Contains("'Dest.Name'", fkf100.GetMessage());
    }
}
