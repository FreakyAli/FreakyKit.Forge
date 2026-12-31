using System.Linq;
using Xunit;

namespace FreakyKit.Forge.Analyzers.Tests;

/// <summary>
/// The analyzer treats a generic forge method (type parameters, the source followed by Func&lt;TIn, TOut&gt;
/// mappers) as a forge method and decides its members with the same mappers the generator calls, so members
/// a mapper maps aren't reported.
/// </summary>
public sealed class GenericForgeMethodAnalyzerTests : AnalyzerTestBase
{
    private static string Source(string types, string forgeBody, string forgeAttr = "[Forge]") => $$"""
        using System;
        using System.Collections.Generic;
        using FreakyKit.Forge;
        namespace TestNs
        {
        {{types}}
            {{forgeAttr}}
            public static partial class F
            {
        {{forgeBody}}
            }
        }
        """;

    [Fact]
    public void MapperMappedMembers_NoMemberDiagnostics()
    {
        var source = Source("""
                public class In<T> { public T? Body { get; set; } public List<T> Items { get; set; } = new(); public int Status { get; set; } }
                public class Out<T> { public T? Body { get; set; } public List<T> Items { get; set; } = new(); public int Status { get; set; } }
            """, """
                    public static partial Out<TOut> Map<TIn, TOut>(In<TIn> source, Func<TIn, TOut> map);
            """);

        foreach (var id in new[] { "FKF100", "FKF101", "FKF200", "FKF300", "FKF546" })
            AssertToolchainNotContainsDiagnostic(source, id);
    }

    [Fact]
    public void GenericMethod_IsAnalyzed_UnmatchedMemberReported()
    {
        // The analyzer reaches generic methods: an unmatched destination member is still FKF100
        var source = Source("""
                public class In<T> { public T? Body { get; set; } }
                public class Out<T> { public T? Body { get; set; } public string Extra { get; set; } = ""; }
            """, """
                    public static partial Out<TOut> Map<TIn, TOut>(In<TIn> source, Func<TIn, TOut> map);
            """);

        var diag = Assert.Single(GetAnalyzerDiagnostics(source), d => d.Id == "FKF100");
        Assert.Contains("Extra", diag.GetMessage());
    }

    [Fact]
    public void RecordConstructorBoundThroughMapper_NoFKF100()
    {
        var source = Source("""
                public record Result<T>(bool Ok, T Value);
            """, """
                    public static partial Result<TOut> Map<TIn, TOut>(Result<TIn> source, Func<TIn, TOut> map);
            """);

        AssertNotContainsDiagnostic(source, "FKF100");
        AssertNotContainsDiagnostic(source, "FKF101");
        AssertToolchainNotContainsDiagnostic(source, "FKF501");
        AssertToolchainNotContainsDiagnostic(source, "FKF502");
    }

    [Fact]
    public void ExplicitMode_GenericCandidateWithoutAttribute_FKF002()
    {
        var source = Source("""
                public class Box<T> { public T? Value { get; set; } }
            """, """
                    public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map);
            """, forgeAttr: "[Forge(Mode = ForgeMode.Explicit)]");

        AssertContainsDiagnostic(source, "FKF002");
    }

    [Fact]
    public void ImplicitMode_HandWrittenGenericMethod_FKF022()
    {
        var source = Source("""
                public class Box<T> { public T? Value { get; set; } }
            """, """
                    public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map);
                    public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map) => new Box<TOut>();
            """);

        AssertContainsDiagnostic(source, "FKF022");
    }

    [Fact]
    public void FKF546_UnusedMapper_ReportedByToolchain()
    {
        var source = Source("""
                public class Box<T> { public T? Value { get; set; } }
            """, """
                    public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map, Func<int, string> format);
            """);

        AssertToolchainDiagnosticSeverity(source, "FKF546", Microsoft.CodeAnalysis.DiagnosticSeverity.Warning);
    }

    [Fact]
    public void FKF545_GenerateExpressionOnGenericMethod_ReportedByToolchain()
    {
        var source = Source("""
                public class Box<T> { public T? Value { get; set; } }
            """, """
                    [ForgeMethod(GenerateExpression = true)]
                    public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map);
            """);

        AssertToolchainDiagnosticSeverity(source, "FKF545", Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
    }

    [Fact]
    public void PayloadWithoutMapper_NestedDisabled_NoFKF300()
    {
        // Mappers aren't nested forge methods: AllowNestedForging doesn't affect them
        var source = Source("""
                public class Box<T> { public T? Value { get; set; } }
            """, """
                    [ForgeMethod(AllowNestedForging = false)]
                    public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map);
            """);

        AssertToolchainNotContainsDiagnostic(source, "FKF300");
        AssertToolchainNotContainsDiagnostic(source, "FKF200");
    }

    // ─── Generic [ForgeIncludes] profiles ─────────────────────────────────────

    private const string EnvelopeTypes = """
            public class Meta { public string Author { get; set; } = ""; }
            public class Envelope<T> { public Meta Meta { get; set; } = new(); public T? Body { get; set; } }
            public class EnvelopeDto<T> { public string MetaAuthor { get; set; } = ""; public T? Body { get; set; } }
            [Forge] public static partial class Profiles
            {
                [ForgeMethod(AllowFlattening = true)]
                public static partial EnvelopeDto<T> ToEnvelope<T>(Envelope<T> source);
            }
        """;

    [Fact]
    public void GenericProfile_ClosedConsumer_ProfileFlattenedMemberNotReported()
    {
        var source = Source(EnvelopeTypes + """
                public class Order { public int Id { get; set; } }
                public class OrderEnvelope : Envelope<Order> { }
                public class OrderEnvelopeDto : EnvelopeDto<Order> { }
            """, """
                    public static partial OrderEnvelopeDto ToDto(OrderEnvelope source);
            """, forgeAttr: "[Forge, ForgeIncludes(typeof(Profiles))]");

        foreach (var id in new[] { "FKF100", "FKF101", "FKF536", "FKF547" })
            AssertToolchainNotContainsDiagnostic(source, id);
    }

    [Fact]
    public void GenericProfile_GenericConsumer_ProfileFlattenedMemberNotReported()
    {
        var source = Source(EnvelopeTypes + """
                public class Tagged<T> : Envelope<T> { public string Tag { get; set; } = ""; }
                public class TaggedDto<T> : EnvelopeDto<T> { public string Tag { get; set; } = ""; }
            """, """
                    public static partial TaggedDto<T> ToTagged<T>(Tagged<T> source);
            """, forgeAttr: "[Forge, ForgeIncludes(typeof(Profiles))]");

        foreach (var id in new[] { "FKF100", "FKF101", "FKF536", "FKF547" })
            AssertToolchainNotContainsDiagnostic(source, id);
    }

    [Fact]
    public void GenericProfile_MapperMissing_MemberNotCoveredByProfile()
    {
        // The profile would map Value (int → string) with its mapper; the closed consumer has none (FKF547), so
        // the profile doesn't cover Value and the consumer's own type mismatch is reported (FKF200)
        var source = Source("""
                public class Base<T> { public T Value { get; set; } = default!; }
                public class BaseDto<T> { public T Value { get; set; } = default!; }
                public class Derived : Base<int> { }
                public class DerivedDto : BaseDto<string> { }
                [Forge] public static partial class Profiles
                {
                    public static partial BaseDto<TOut> ToBase<TIn, TOut>(Base<TIn> source, Func<TIn, TOut> map);
                }
            """, """
                    public static partial DerivedDto ToDto(Derived source);
            """, forgeAttr: "[Forge, ForgeIncludes(typeof(Profiles))]");

        AssertToolchainContainsDiagnostic(source, "FKF200");
    }

    [Fact]
    public void ProfileConstructorParameterBoundByMapper_IsNotCountedAsAnInheritedAssignment()
    {
        // The profile's constructor sets Value through 'map', so the generated profile has no Value assignment for
        // the consumer to inherit. The consumer doesn't include fields, so its generated method maps nothing (FKF042).
        var source = $$"""
            using System;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Page<T> { public T Value = default!; }
                public class PageDto<T> { public PageDto(T value) { Value = value; } public T Value; }
                public class Search<T> : Page<T> { }
                public class SearchDto<T> : PageDto<T> { public SearchDto() : base(default!) { } }

                [Forge]
                public static partial class Profiles
                {
                    [ForgeMethod(ShouldIncludeFields = true)]
                    public static partial PageDto<TOut> ToPage<TIn, TOut>(Page<TIn> source, Func<TIn, TOut> map);
                }

                [Forge, ForgeIncludes(typeof(Profiles))]
                public static partial class F
                {
                    public static partial SearchDto<B> ToSearch<A, B>(Search<A> source, Func<A, B> map);
                }
            }
            """;

        AssertContainsDiagnostic(source, "FKF042");
    }
}
