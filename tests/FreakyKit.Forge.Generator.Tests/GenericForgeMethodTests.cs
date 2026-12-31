using System.Linq;
using Microsoft.CodeAnalysis;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

/// <summary>
/// Generic forge methods: one declaration for every payload type. The method declares type parameters and takes
/// the source followed by <c>Func&lt;TIn, TOut&gt;</c> mapper parameters; the generator maps the wrapper's own
/// members and calls a mapper for every value only it can map (whole members, collection elements, dictionary
/// values, constructor arguments).
/// </summary>
public sealed class GenericForgeMethodTests : GeneratorTestBase
{
    private const string Wrappers = """
        public class ApiResponse<T>
        {
            public int Status { get; set; }
            public string? Message { get; set; }
            public T? Data { get; set; }
            public List<T> Items { get; set; } = new();
            public Dictionary<string, T> ByKey { get; set; } = new();
        }
        public class Person { public string Name { get; set; } = ""; }
        public class PersonDto { public string Name { get; set; } = ""; }
        """;

    private static string Source(string forgeBody, string types = Wrappers, string forgeAttr = "[Forge]") => $$"""
        using System;
        using System.Collections.Generic;
        using FreakyKit.Forge;
        namespace TestNs
        {
        {{types}}
            {{forgeAttr}}
            public static partial class Forges
            {
        {{forgeBody}}
            }
        }
        """;

    [Fact]
    public void Wrapper_MapsOwnMembers_AndCallsMapperForPayloadMembers()
    {
        var result = RunGenerator(Source("""
                    public static partial ApiResponse<TOut> ToResponse<TIn, TOut>(ApiResponse<TIn> source, Func<TIn, TOut> map);
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("public static partial ApiResponse<TOut> ToResponse<TIn, TOut>(ApiResponse<TIn> source, global::System.Func<TIn, TOut> map)", generated);
        Assert.Contains("Status = source.Status", generated);
        Assert.Contains("Message = source.Message", generated);
        Assert.Contains("Data = source.Data != null ? map(source.Data) : default!", generated);
        Assert.Contains("source.Items.Select(x => map(x)).ToList()", generated);
        Assert.Contains("source.ByKey.ToDictionary(__kvp => __kvp.Key, __kvp => map(__kvp.Value))", generated);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF546");
    }

    [Fact]
    public void ExtensionForwarder_IsGeneric_AndPassesMappers()
    {
        var result = RunGenerator(Source("""
                    public static partial ApiResponse<TOut> ToResponse<TIn, TOut>(ApiResponse<TIn> source, Func<TIn, TOut> map);
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("public static ApiResponse<TOut> ToResponse<TIn, TOut>(this ApiResponse<TIn> source, global::System.Func<TIn, TOut> map)", generated);
        Assert.Contains("return Forges.ToResponse<TIn, TOut>(source, map);", generated);
    }

    [Fact]
    public void Constraints_AreRepeatedOnImplementationAndForwarder()
    {
        var result = RunGenerator(Source("""
                    public static partial ApiResponse<TOut> ToResponse<TIn, TOut>(ApiResponse<TIn> source, Func<TIn, TOut> map)
                        where TIn : class
                        where TOut : class, IComparable<TOut>, new();
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        var constraints = " where TIn : class where TOut : class, global::System.IComparable<TOut>, new()";
        Assert.Contains("global::System.Func<TIn, TOut> map)" + constraints, generated);
        Assert.Equal(2, generated.Split(new[] { constraints }, System.StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void ValueTypePayload_CallsMapperWithoutNullGuard()
    {
        var result = RunGenerator(Source("""
                    public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map) where TIn : struct;
            """, types: """
                public class Box<T> { public T Value { get; set; } = default!; }
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("Value = map(source.Value)", generated);
        Assert.DoesNotContain("source.Value != null", generated);
    }

    [Fact]
    public void RecordConstructorParameter_BoundThroughMapper()
    {
        var result = RunGenerator(Source("""
                    public static partial Result<TOut> Map<TIn, TOut>(Result<TIn> source, Func<TIn, TOut> map);
            """, types: """
                public record Result<T>(bool Ok, T Value);
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("new Result<TOut>(source.Ok, source.Value != null ? map(source.Value) : default!)", generated);
    }

    [Fact]
    public void GenericCopy_WithoutMappers_AssignsTypeParameterMembersDirectly()
    {
        var result = RunGenerator(Source("""
                    public static partial Box<T> Copy<T>(Box<T> source);
            """, types: """
                public class Box<T> { public T Value { get; set; } = default!; public string Label { get; set; } = ""; }
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("public static partial Box<T> Copy<T>(Box<T> source)", generated);
        Assert.Contains("Value = source.Value", generated);
        Assert.Contains("public static Box<T> Copy<T>(this Box<T> source)", generated);
    }

    [Fact]
    public void CollectionProjection_CallsMapperPerElement()
    {
        var result = RunGenerator(Source("""
                    public static partial List<TOut> MapAll<TIn, TOut>(List<TIn> source, Func<TIn, TOut> map);
            """, types: ""));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("public static partial List<TOut> MapAll<TIn, TOut>(List<TIn> source, global::System.Func<TIn, TOut> map)", generated);
        Assert.Contains("source.Select(x => map(x)).ToList()", generated);
    }

    [Fact]
    public void DictionaryProjection_CallsMapperPerValue()
    {
        var result = RunGenerator(Source("""
                    public static partial Dictionary<string, TOut> MapValues<TIn, TOut>(Dictionary<string, TIn> source, Func<TIn, TOut> map);
            """, types: ""));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result[__kvp.Key] = map(__kvp.Value);", generated);
    }

    [Fact]
    public void SeveralTypeParameterPairs_EachUsesItsMapper()
    {
        var result = RunGenerator(Source("""
                    public static partial Either<TL2, TR2> Map<TL1, TR1, TL2, TR2>(Either<TL1, TR1> source, Func<TL1, TL2> mapLeft, Func<TR1, TR2> mapRight);
            """, types: """
                public class Either<TL, TR> { public TL? Left { get; set; } public TR? Right { get; set; } }
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("Left = source.Left != null ? mapLeft(source.Left) : default!", generated);
        Assert.Contains("Right = source.Right != null ? mapRight(source.Right) : default!", generated);
    }

    [Fact]
    public void ConcreteMemberWithDifferentType_UsesNestedForgeMethod()
    {
        var result = RunGenerator(Source("""
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial Out<TOut> Map<TIn, TOut>(In<TIn> source, Func<TIn, TOut> map);
                    public static partial PersonDto ToDto(Person source);
            """, types: Wrappers + """
                public class In<T> { public T? Body { get; set; } public Person Sender { get; set; } = new(); }
                public class Out<T> { public T? Body { get; set; } public PersonDto Sender { get; set; } = new(); }
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("Body = source.Body != null ? map(source.Body) : default!", generated);
        Assert.Contains("Sender = source.Sender != null ? ToDto(source.Sender) : null", generated);
    }

    [Fact]
    public void PayloadWithoutMatchingMapper_IsTypeMismatch()
    {
        var result = RunGenerator(Source("""
                    public static partial Out<TOut> Map<TIn, TOut, TOther>(In<TIn> source, Func<TIn, TOther> map);
            """, types: """
                public class In<T> { public T? Body { get; set; } }
                public class Out<T> { public T? Body { get; set; } }
            """));

        AssertHasError(result, "FKF200");
        AssertNoGeneratedSource(result);
    }

    [Fact]
    public void NullFallbackOnUnconstrainedPayload_NoFKF314_AndDefaultConstructs()
    {
        // An unconstrained type parameter can hold null, so NullFallback applies (FKF314 is for value types)
        var result = RunGenerator(Source("""
                    public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map) where TOut : new();
            """, types: """
                public class Box<T>
                {
                    [ForgeMap("Value", NullFallback = NullFallback.DefaultConstruct)]
                    public T? Value { get; set; }
                }
            """));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF314");
        Assert.Contains("Value = source.Value != null ? map(source.Value) : new TOut()", AssertSingleGeneratedFile(result));
    }

    [Fact]
    public void NullFallbackOnStructPayload_FKF314()
    {
        var result = RunGenerator(Source("""
                    public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map) where TIn : struct;
            """, types: """
                public class Box<T>
                {
                    [ForgeMap("Value", NullFallback = NullFallback.DefaultConstruct)]
                    public T Value { get; set; } = default!;
                }
            """));

        Assert.Single(result.Diagnostics, d => d.Id == "FKF314");
    }

    // ─── Generic update methods ───────────────────────────────────────────────

    [Fact]
    public void GenericUpdate_AssignsInPlace_AndCallsMapper()
    {
        var result = RunGenerator(Source("""
                    public static partial void Apply<TIn, TOut>(ApiResponse<TIn> source, ApiResponse<TOut> dest, Func<TIn, TOut> map)
                        where TOut : class;
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("public static partial void Apply<TIn, TOut>(ApiResponse<TIn> source, ApiResponse<TOut> dest, global::System.Func<TIn, TOut> map) where TOut : class", generated);
        Assert.Contains("dest.Status = source.Status;", generated);
        Assert.Contains("dest.Data = source.Data != null ? map(source.Data) : default!;", generated);
        Assert.Contains("dest.Items = source.Items != null ? source.Items.Select(x => map(x)).ToList() : null;", generated);
        Assert.Contains("public static void Apply<TIn, TOut>(this ApiResponse<TIn> source, ApiResponse<TOut> dest, global::System.Func<TIn, TOut> map) where TOut : class", generated);
        Assert.Contains("Forges.Apply<TIn, TOut>(source, dest, map);", generated);
        Assert.Contains(result.Diagnostics, d => d.Id == "FKF040");
    }

    [Fact]
    public void GenericUpdate_WithoutMappers_SameTypeArgument()
    {
        var result = RunGenerator(Source("""
                    public static partial void CopyInto<T>(Box<T> source, Box<T> dest);
            """, types: """
                public class Box<T> { public T? Value { get; set; } public string Label { get; set; } = ""; }
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("public static partial void CopyInto<T>(Box<T> source, Box<T> dest)", generated);
        Assert.Contains("dest.Value = source.Value;", generated);
    }

    [Fact]
    public void GenericUpdate_UnusedMapper_FKF546()
    {
        var result = RunGenerator(Source("""
                    public static partial void Apply<TIn, TOut>(Box<TIn> source, Box<TOut> dest, Func<TIn, TOut> map, Func<int, string> format);
            """, types: """
                public class Box<T> { public T? Value { get; set; } }
            """));

        AssertNoErrors(result);
        Assert.Contains("'format'", Assert.Single(result.Diagnostics, d => d.Id == "FKF546").GetMessage());
    }

    // ─── FKF546 ───────────────────────────────────────────────────────────────

    [Fact]
    public void FKF546_UnusedMapper_WarnsAndStillGenerates()
    {
        var result = RunGenerator(Source("""
                    public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map, Func<string, int> parse);
            """, types: """
                public class Box<T> { public T? Value { get; set; } public string Label { get; set; } = ""; }
            """));

        AssertNoErrors(result);
        var diag = Assert.Single(result.Diagnostics, d => d.Id == "FKF546");
        Assert.Equal(DiagnosticSeverity.Warning, diag.Severity);
        Assert.Contains("'parse'", diag.GetMessage());
        Assert.Contains("'Map'", diag.GetMessage());
        Assert.Contains("'string' to 'int'", diag.GetMessage());
        Assert.Contains("Label = source.Label", AssertSingleGeneratedFile(result));
    }

    // ─── FKF545 ───────────────────────────────────────────────────────────────

    [Fact]
    public void FKF545_GenerateExpression_IsError()
    {
        var result = RunGenerator(Source("""
                    [ForgeMethod(GenerateExpression = true)]
                    public static partial ApiResponse<TOut> ToResponse<TIn, TOut>(ApiResponse<TIn> source, Func<TIn, TOut> map);
            """));

        var diag = Assert.Single(result.Diagnostics, d => d.Id == "FKF545");
        Assert.Equal(DiagnosticSeverity.Error, diag.Severity);
        Assert.Contains("expression property", diag.GetMessage());
        AssertNoGeneratedSource(result);
    }

    [Fact]
    public void FKF545_Polymorphic_IsError()
    {
        var result = RunGenerator(Source("""
                    [ForgePolymorphic(typeof(Person), "ToDto")]
                    public static partial ApiResponse<TOut> ToResponse<TIn, TOut>(ApiResponse<TIn> source, Func<TIn, TOut> map);
                    public static partial PersonDto ToDto(Person source);
            """));

        var diag = Assert.Single(result.Diagnostics, d => d.Id == "FKF545");
        Assert.Contains("polymorphic dispatch", diag.GetMessage());
    }

    [Fact]
    public void FKF545_DictionaryToObject_IsError()
    {
        var result = RunGenerator(Source("""
                    public static partial Box<T> FromDictionary<T>(Dictionary<string, object> source);
            """, types: """
                public class Box<T> { public T? Value { get; set; } }
            """));

        var diag = Assert.Single(result.Diagnostics, d => d.Id == "FKF545");
        Assert.Contains("dictionary and an object", diag.GetMessage());
    }

    // ─── FKF021 ───────────────────────────────────────────────────────────────

    [Fact]
    public void FKF021_TwoMappersForTheSamePair()
    {
        var result = RunGenerator(Source("""
                    [ForgeMethod]
                    public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> a, Func<TIn, TOut> b);
            """, types: """
                public class Box<T> { public T? Value { get; set; } }
            """));

        var diag = Assert.Single(result.Diagnostics, d => d.Id == "FKF021");
        Assert.Contains("more than one mapper", diag.GetMessage());
    }

    [Fact]
    public void ImplicitMode_GenericMethodWithNonMapperParameter_IsNotAForgeMethod()
    {
        var result = RunGenerator(Source("""
                    public static partial Box<T> Map<T>(Box<T> source, int extra);
                    public static partial Box<T> Map<T>(Box<T> source, int extra) => source;
            """, types: """
                public class Box<T> { public T? Value { get; set; } }
            """));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF021");
    }

    // ─── FKF527 on generic types ──────────────────────────────────────────────

    [Fact]
    public void FKF527_NotReported_ForGenericTypeUsedByGenericMethod()
    {
        var result = RunGenerator(Source("""
                    public static partial Out<TOut> Map<TIn, TOut>(In<TIn> source, Func<TIn, TOut> map);
            """, types: """
                public class In<T> { [ForgeMap("Body")] public T? Payload { get; set; } }
                public class Out<T> { public T? Body { get; set; } }
            """));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF527");
        Assert.Contains("Body = source.Payload != null ? map(source.Payload) : default!", AssertSingleGeneratedFile(result));
    }

    [Fact]
    public void FKF527_NotReported_ForGenericTypeUsedClosed()
    {
        var result = RunGenerator(Source("""
                    public static partial PersonView ToView(In<Person> source);
            """, types: """
                public class Person { public string Name { get; set; } = ""; }
                public class In<T> { [ForgeMap("Body")] public T? Payload { get; set; } }
                public class PersonView { public Person? Body { get; set; } }
            """));

        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF527");
    }
}
