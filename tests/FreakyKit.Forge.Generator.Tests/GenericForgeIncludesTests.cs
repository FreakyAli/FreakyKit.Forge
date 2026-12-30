using System.Linq;
using Microsoft.CodeAnalysis;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

/// <summary>
/// Generic methods in <c>[ForgeIncludes]</c> profiles: the profile method's type arguments are inferred from the
/// consuming method's source and destination types (or their base types), and the profile is decided for those types.
/// An inherited assignment that calls one of the profile's mappers calls the consuming method's mapper with the same
/// types instead (FKF547 when there is none).
/// </summary>
public sealed class GenericForgeIncludesTests : GeneratorTestBase
{
    private static string Source(string types, string profileBody, string consumerBody) => $$"""
        using System;
        using System.Collections.Generic;
        using FreakyKit.Forge;
        namespace TestNs
        {
        {{types}}
            [Forge]
            public static partial class Profiles
            {
        {{profileBody}}
            }

            [Forge, ForgeIncludes(typeof(Profiles))]
            public static partial class Forges
            {
        {{consumerBody}}
            }
        }
        """;

    [Fact]
    public void ClosedConsumer_InheritsFromGenericProfile_InferredThroughBaseTypes()
    {
        // The profile flattens Meta.Author; the consuming method doesn't flatten, so only the profile maps it
        var result = RunGenerator(Source("""
                public class Meta { public string Author { get; set; } = ""; }
                public class Envelope<T> { public Meta Meta { get; set; } = new(); public T? Body { get; set; } }
                public class EnvelopeDto<T> { public string MetaAuthor { get; set; } = ""; public T? Body { get; set; } }
                public class Order { public int Id { get; set; } }
                public class OrderEnvelope : Envelope<Order> { public string Channel { get; set; } = ""; }
                public class OrderEnvelopeDto : EnvelopeDto<Order> { public string Channel { get; set; } = ""; }
            """, """
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial EnvelopeDto<T> ToEnvelope<T>(Envelope<T> source);
            """, """
                    public static partial OrderEnvelopeDto ToDto(OrderEnvelope source);
            """));

        AssertNoErrors(result);
        var generated = AssertGeneratedFiles(result, 2);
        Assert.Contains("__result.MetaAuthor = source.Meta?.Author", generated);
        Assert.Contains("__result.Channel = source.Channel", generated);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF536" || d.Id == "FKF543" || d.Id == "FKF547");
    }

    [Fact]
    public void GenericConsumer_ProfileMapperCalls_RenamedToConsumingMapper()
    {
        // The profile includes fields; the consuming method doesn't, so the Value field and the All field are only
        // mapped by the profile, through its mapper. Inherited, they call the consumer's mapper 'convert'.
        var result = RunGenerator(Source("""
                public class Base<T> { public T Value; public List<T> All = new(); }
                public class BaseDto<T> { public T Value; public List<T> All = new(); }
                public class Derived<T> : Base<T> { public string Name { get; set; } = ""; }
                public class DerivedDto<T> : BaseDto<T> { public string Name { get; set; } = ""; }
            """, """
                    [ForgeMethod(ShouldIncludeFields = true)]
                    public static partial BaseDto<TOut> ToBase<TIn, TOut>(Base<TIn> source, Func<TIn, TOut> map);
            """, """
                    public static partial DerivedDto<B> ToDto<A, B>(Derived<A> item, Func<A, B> convert);
            """));

        AssertNoErrors(result);
        var generated = AssertGeneratedFiles(result, 2);
        Assert.Contains("__result.Value = item.Value != null ? convert(item.Value) : default!", generated);
        Assert.Contains("item.All.Select(x => convert(x)).ToList()", generated);
        Assert.Contains("__result.Name = item.Name", generated);
        // convert is only called by inherited assignments: it's used, so no FKF546
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF546");
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF547");
    }

    [Fact]
    public void GenericUpdateConsumer_InheritsFromGenericUpdateProfile()
    {
        var result = RunGenerator(Source("""
                public class Base<T> { public T Value; }
                public class BaseDto<T> { public T Value; }
                public class Derived<T> : Base<T> { public string Name { get; set; } = ""; }
                public class DerivedDto<T> : BaseDto<T> { public string Name { get; set; } = ""; }
            """, """
                    [ForgeMethod(ShouldIncludeFields = true)]
                    public static partial void ApplyBase<TIn, TOut>(Base<TIn> source, BaseDto<TOut> dest, Func<TIn, TOut> map);
            """, """
                    public static partial void Apply<A, B>(Derived<A> s, DerivedDto<B> d, Func<A, B> convert);
            """));

        AssertNoErrors(result);
        var generated = AssertGeneratedFiles(result, 2);
        Assert.Contains("d.Value = s.Value != null ? convert(s.Value) : default!", generated);
        Assert.Contains("d.Name = s.Name", generated);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF546" || d.Id == "FKF547");
    }

    [Fact]
    public void FKF547_ConsumerWithoutMatchingMapper_MemberNotInherited()
    {
        // Constructed for Derived : Base<int> → DerivedDto : BaseDto<string>, the profile maps Value with
        // Func<int, string>; the closed consuming method has no such mapper
        var result = RunGenerator(Source("""
                public class Base<T> { public T Value; public int Version; }
                public class BaseDto<T> { public T Value; public int Version; }
                public class Derived : Base<int> { public string Name { get; set; } = ""; }
                public class DerivedDto : BaseDto<string> { public string Name { get; set; } = ""; }
            """, """
                    [ForgeMethod(ShouldIncludeFields = true)]
                    public static partial BaseDto<TOut> ToBase<TIn, TOut>(Base<TIn> source, Func<TIn, TOut> map);
            """, """
                    public static partial DerivedDto ToDto(Derived source);
            """));

        AssertNoErrors(result);
        var diag = Assert.Single(result.Diagnostics, d => d.Id == "FKF547");
        Assert.Equal(DiagnosticSeverity.Warning, diag.Severity);
        var message = diag.GetMessage();
        Assert.Contains("'Value'", message);
        Assert.Contains("'ToBase'", message);
        Assert.Contains("'map'", message);
        Assert.Contains("'int' to 'string'", message);
        Assert.Contains("'ToDto'", message);

        var generated = AssertGeneratedFiles(result, 2);
        var toDto = generated.Substring(generated.IndexOf("DerivedDto ToDto(", System.StringComparison.Ordinal));
        Assert.Contains("__result.Version = source.Version", toDto);
        Assert.DoesNotContain("__result.Value", toDto);
    }

    [Fact]
    public void FKF547_GenericConsumerWithMapperOfOtherTypes()
    {
        var result = RunGenerator(Source("""
                public class Base<T> { public T Value; }
                public class BaseDto<T> { public T Value; }
                public class Derived<T> : Base<T> { public string Name { get; set; } = ""; }
                public class DerivedDto<T> : BaseDto<T> { public string Name { get; set; } = ""; }
            """, """
                    [ForgeMethod(ShouldIncludeFields = true)]
                    public static partial BaseDto<TOut> ToBase<TIn, TOut>(Base<TIn> source, Func<TIn, TOut> map);
            """, """
                    public static partial DerivedDto<B> ToDto<A, B>(Derived<A> item, Func<B, A> back);
            """));

        Assert.Contains("'A' to 'B'", Assert.Single(result.Diagnostics, d => d.Id == "FKF547").GetMessage());
        // 'back' converts the wrong way and nothing else calls it
        Assert.Contains(result.Diagnostics, d => d.Id == "FKF546");
    }

    [Fact]
    public void ConstraintNotSatisfied_ProfileNotCompatible_FKF536()
    {
        var result = RunGenerator(Source("""
                public class Meta { public string Author { get; set; } = ""; }
                public class Envelope<T> { public Meta Meta { get; set; } = new(); public T? Body { get; set; } }
                public class EnvelopeDto<T> { public string MetaAuthor { get; set; } = ""; public T? Body { get; set; } }
                public class TextEnvelope : Envelope<string> { }
                public class TextEnvelopeDto : EnvelopeDto<string> { }
            """, """
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial EnvelopeDto<T> ToEnvelope<T>(Envelope<T> source) where T : struct;
            """, """
                    public static partial TextEnvelopeDto ToDto(TextEnvelope source);
            """));

        Assert.Contains(result.Diagnostics, d => d.Id == "FKF536");
        var generated = AssertGeneratedFiles(result, 2);
        Assert.DoesNotContain("source.Meta?.Author", generated.Substring(generated.IndexOf("TextEnvelopeDto ToDto(", System.StringComparison.Ordinal)));
    }

    [Fact]
    public void TypeParameterInferredTwoWays_ProfileNotCompatible_FKF536()
    {
        // T would be int from the source and string from the destination
        var result = RunGenerator(Source("""
                public class Meta { public string Author { get; set; } = ""; }
                public class Envelope<T> { public Meta Meta { get; set; } = new(); }
                public class EnvelopeDto<T> { public string MetaAuthor { get; set; } = ""; }
                public class IntEnvelope : Envelope<int> { }
                public class TextEnvelopeDto : EnvelopeDto<string> { }
            """, """
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial EnvelopeDto<T> ToEnvelope<T>(Envelope<T> source);
            """, """
                    public static partial TextEnvelopeDto ToDto(IntEnvelope source);
            """));

        Assert.Contains(result.Diagnostics, d => d.Id == "FKF536");
    }

    [Fact]
    public void FKF547_MemberTheConsumerCollects_IsNotTreatedAsCoveredByTheProfile()
    {
        // Without the profile's mapper the inherited Value assignment is dropped (FKF547), so the consumer's own
        // int → string mismatch must be reported rather than left unmapped
        var result = RunGenerator(Source("""
                public class Base<T> { public T Value { get; set; } = default!; }
                public class BaseDto<T> { public T Value { get; set; } = default!; }
                public class Derived : Base<int> { }
                public class DerivedDto : BaseDto<string> { }
            """, """
                    public static partial BaseDto<TOut> ToBase<TIn, TOut>(Base<TIn> source, Func<TIn, TOut> map);
            """, """
                    public static partial DerivedDto ToDto(Derived source);
            """));

        AssertHasError(result, "FKF200");
    }

    [Fact]
    public void GenericProfileWithGenericHook_StillInherited()
    {
        // The profile's hook belongs to the profile's own method: the consumer inherits assignments only
        var result = RunGenerator(Source("""
                public class Meta { public string Author { get; set; } = ""; }
                public class Envelope<T> { public Meta Meta { get; set; } = new(); public T? Body { get; set; } }
                public class EnvelopeDto<T> { public string MetaAuthor { get; set; } = ""; public T? Body { get; set; } }
                public class OrderEnvelope : Envelope<int> { }
                public class OrderEnvelopeDto : EnvelopeDto<int> { }
            """, """
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial EnvelopeDto<T> ToEnvelope<T>(Envelope<T> source);
                    static partial void OnAfterToEnvelope<T>(Envelope<T> source, EnvelopeDto<T> result);
                    static partial void OnAfterToEnvelope<T>(Envelope<T> source, EnvelopeDto<T> result) { }
            """, """
                    public static partial OrderEnvelopeDto ToDto(OrderEnvelope source);
            """));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF543");
        var generated = AssertGeneratedFiles(result, 2);
        var toDto = generated.Substring(generated.IndexOf("OrderEnvelopeDto ToDto(", System.StringComparison.Ordinal));
        Assert.Contains("__result.MetaAuthor = source.Meta?.Author", toDto);
        Assert.DoesNotContain("OnAfterToEnvelope", toDto);
    }
}
