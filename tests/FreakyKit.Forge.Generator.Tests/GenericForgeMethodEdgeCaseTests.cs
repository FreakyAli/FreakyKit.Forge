using System.Linq;
using Microsoft.CodeAnalysis;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

/// <summary>
/// Generic forge method edge cases: keyword identifiers, temporaries that would clash with parameter names,
/// extension forwarders whose type arguments can't be inferred, nullable value-type mapper inputs, generic hooks
/// with other type parameter names, generic methods as nested candidates, constraint checks when a generic profile
/// is constructed, and constructed profile methods not being shared between consuming methods.
/// </summary>
public sealed class GenericForgeMethodEdgeCaseTests : GeneratorTestBase
{
    private static string Source(string body) => $$"""
        using System;
        using System.Collections.Generic;
        using FreakyKit.Forge;
        namespace TestNs
        {
        {{body}}
        }
        """;

    [Fact]
    public void ExtensionForwarder_PassesTypeArguments_WhenOneOnlyAppearsInTheReturnType()
    {
        // TOut appears only in the return type: a call without type arguments wouldn't compile (CS0411)
        var result = RunGenerator(Source("""
                public class Box<T> { public int Id { get; set; } }
                [Forge]
                public static partial class Forges
                {
                    public static partial Box<TOut> Relabel<TIn, TOut>(Box<TIn> source);
                }
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("return Forges.Relabel<TIn, TOut>(source);", generated);
    }

    [Fact]
    public void KeywordIdentifiers_AreEscapedInGeneratedCode()
    {
        var result = RunGenerator(Source("""
                public class Box<T> { public T Value { get; set; } = default!; public List<T> All { get; set; } = new(); public int Id { get; set; } }
                [Forge]
                public static partial class Forges
                {
                    public static partial Box<@out> Map<@in, @out>(Box<@in> @event, Func<@in, @out> @class) where @in : class;
                    public static partial void Apply<@in, @out>(Box<@in> @event, Box<@out> @base, Func<@in, @out> @class);
                }
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("public static partial Box<@out> Map<@in, @out>(Box<@in> @event, global::System.Func<@in, @out> @class) where @in : class", generated);
        Assert.Contains("__result.Value = @event.Value != null ? @class(@event.Value) : default!;", generated);
        Assert.Contains("@base.Id = @event.Id;", generated);
        Assert.Contains("return Forges.Map<@in, @out>(@event, @class);", generated);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF546");
    }

    [Fact]
    public void MapperNamedX_ElementLambdaUsesAnotherName()
    {
        var result = RunGenerator(Source("""
                public class Box<T> { public List<T> All { get; set; } = new(); public Dictionary<string, T> ByKey { get; set; } = new(); }
                [Forge]
                public static partial class Forges
                {
                    public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> x);
                    public static partial List<TOut> MapAll<TIn, TOut>(List<TIn> x, Func<TIn, TOut> map);
                    public static partial Dictionary<string, TOut> MapDict<TIn, TOut>(Dictionary<string, TIn> source, Func<TIn, TOut> __kvp);
                }
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("source.All.Select(__x1 => x(__x1))", generated);
        Assert.Contains("x.Select(__x1 => map(__x1))", generated);
        Assert.Contains("foreach (var __kvp1 in source)", generated);
        Assert.Contains("__result[__kvp1.Key] = __kvp(__kvp1.Value);", generated);
    }

    [Fact]
    public void NullableValueTypeMapperInput_NullIsNotPassedToTheMapper()
    {
        var result = RunGenerator(Source("""
                public class In<T> where T : struct { public T? Value { get; set; } }
                public class Out<T> { public T Value { get; set; } = default!; }
                [Forge]
                public static partial class Forges
                {
                    public static partial Out<TOut> Map<TIn, TOut>(In<TIn> source, Func<TIn?, TOut> map) where TIn : struct;
                }
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.Value = source.Value != null ? map(source.Value) : default!;", generated);
    }

    [Fact]
    public void GenericHook_WithOtherTypeParameterNames_IsCalled()
    {
        var result = RunGenerator(Source("""
                public class Box<T> { public T Value { get; set; } = default!; }
                [Forge]
                public static partial class Forges
                {
                    public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map);
                    static partial void OnBeforeMap<A>(Box<A> source);
                    static partial void OnAfterMap<B, A>(Box<A> source, Box<B> result);
                }
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("OnBeforeMap(source);", generated);
        Assert.Contains("OnAfterMap(source, __result);", generated);
        Assert.Contains(result.Diagnostics, d => d.Id == "FKF050");
        Assert.Contains(result.Diagnostics, d => d.Id == "FKF051");
    }

    [Fact]
    public void GenericHook_WhoseTypesDontFit_IsNotCalled()
    {
        var result = RunGenerator(Source("""
                public class Box<T> { public T Value { get; set; } = default!; }
                public class Other<T> { }
                [Forge]
                public static partial class Forges
                {
                    public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map);
                    static partial void OnAfterMap<A, B>(Other<A> source, Box<B> result);
                }
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.DoesNotContain("OnAfterMap(", generated);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF051");
    }

    [Fact]
    public void GenericMethod_IsNotANestedForgeCandidate()
    {
        // Relabel's Box<TIn> → Box<TOut> reads like Map's member types by name, but the call couldn't supply
        // TOut; the member has no mapping (FKF200) instead of an uncompilable call
        var result = RunGenerator(Source("""
                public class Box<T> { public int Id { get; set; } }
                public class Outer<T> { public T Value { get; set; } = default!; public Box<T> Inner { get; set; } = new(); }
                [Forge]
                public static partial class Forges
                {
                    public static partial Box<TOut> Relabel<TIn, TOut>(Box<TIn> source);
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial Outer<TOut> Map<TIn, TOut>(Outer<TIn> source, Func<TIn, TOut> map);
                }
            """));

        AssertHasError(result, "FKF200");
        Assert.DoesNotContain(result.CompilationDiagnostics, d => d.Id == "CS0411");
    }

    [Fact]
    public void GenericProfile_ConsumerTypeParameterSatisfiesConstraintThroughItsOwnConstraint()
    {
        var result = RunGenerator(Source("""
                public interface IEntity { int Id { get; } }
                public interface IAuditedEntity : IEntity { }
                public class Base<T> { public T Value { get; set; } = default!; public int Version { get; set; } }
                public class BaseDto<T> { public T Value { get; set; } = default!; public int Version { get; set; } }
                public class Derived<T> : Base<T> { }
                public class DerivedDto<T> : BaseDto<T> { }
                [Forge]
                public static partial class Profiles
                {
                    public static partial BaseDto<T> ToBase<T>(Base<T> source) where T : IEntity;
                }
                [Forge, ForgeIncludes(typeof(Profiles))]
                public static partial class Forges
                {
                    public static partial DerivedDto<A> ToDto<A>(Derived<A> source) where A : IAuditedEntity;
                }
            """));

        AssertNoErrors(result);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "FKF536");
        Assert.Contains(result.Diagnostics, d => d.Id == "FKF537");
    }

    [Theory]
    [InlineData("int", false)]        // int : IComparable<int>
    [InlineData("Plain", true)]       // Plain doesn't implement IComparable<Plain>
    public void GenericProfile_SelfReferencingConstraint_CheckedWithInferredArguments(string payload, bool expectNoCompatible)
    {
        var result = RunGenerator(Source($$"""
                public class Plain { }
                public class Base<T> { public int Version { get; set; } }
                public class BaseDto<T> { public int Version { get; set; } }
                public class Derived : Base<{{payload}}> { public string Name { get; set; } = ""; }
                public class DerivedDto : BaseDto<{{payload}}> { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class Profiles
                {
                    public static partial BaseDto<T> ToBase<T>(Base<T> source) where T : IComparable<T>;
                }
                [Forge, ForgeIncludes(typeof(Profiles))]
                public static partial class Forges
                {
                    public static partial DerivedDto ToDto(Derived source);
                }
            """));

        AssertNoErrors(result);
        Assert.Equal(expectNoCompatible, result.Diagnostics.Any(d => d.Id == "FKF536"));
    }

    [Theory]
    [InlineData("Animal", "Dog", true)]    // TOut = Animal doesn't derive from TIn = Dog
    [InlineData("Dog", "Animal", false)]   // TOut = Dog : TIn = Animal
    public void GenericProfile_NakedTypeParameterConstraint_CheckedWithInferredArguments(string outArg, string inArg, bool expectNoCompatible)
    {
        var result = RunGenerator(Source($$"""
                public class Animal { }
                public class Dog : Animal { }
                public class Base<T> { public int Version { get; set; } }
                public class BaseDto<T> { public int Version { get; set; } }
                public class Derived : Base<{{inArg}}> { public string Name { get; set; } = ""; }
                public class DerivedDto : BaseDto<{{outArg}}> { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class Profiles
                {
                    public static partial BaseDto<TOut> ToBase<TIn, TOut>(Base<TIn> source) where TOut : TIn;
                }
                [Forge, ForgeIncludes(typeof(Profiles))]
                public static partial class Forges
                {
                    public static partial DerivedDto ToDto(Derived source);
                }
            """));

        AssertNoErrors(result);
        Assert.Equal(expectNoCompatible, result.Diagnostics.Any(d => d.Id == "FKF536"));
    }

    [Fact]
    public void GenericProfile_ConstructedForEachConsumer_ConstraintsShapeTheNullChecks()
    {
        // Both consumers construct ToBase<A, B>; A is a struct in one and unconstrained in the other. A model shared
        // between them would null-check the struct (CS0019) or skip the check for the unconstrained one.
        var result = RunGenerator(Source("""
                public class Base<T> { public T Value = default!; }
                public class BaseDto<T> { public T Value = default!; }
                public class Derived<T> : Base<T> { public int Id { get; set; } }
                public class DerivedDto<T> : BaseDto<T> { public int Id { get; set; } }
                [Forge]
                public static partial class Profiles
                {
                    [ForgeMethod(ShouldIncludeFields = true)]
                    public static partial BaseDto<TOut> ToBase<TIn, TOut>(Base<TIn> source, Func<TIn, TOut> map);
                }
                [Forge, ForgeIncludes(typeof(Profiles))]
                public static partial class Forges
                {
                    public static partial DerivedDto<B> ToStruct<A, B>(Derived<A> source, Func<A, B> map) where A : struct;
                    public static partial DerivedDto<B> ToAny<A, B>(Derived<A> source, Func<A, B> map);
                }
            """));

        AssertNoErrors(result);
        var generated = AssertGeneratedFiles(result, 2);
        var toStruct = generated.Substring(generated.IndexOf("DerivedDto<B> ToStruct<A, B>(", System.StringComparison.Ordinal));
        toStruct = toStruct.Substring(0, toStruct.IndexOf("return __result;", System.StringComparison.Ordinal));
        var toAny = generated.Substring(generated.IndexOf("DerivedDto<B> ToAny<A, B>(", System.StringComparison.Ordinal));
        toAny = toAny.Substring(0, toAny.IndexOf("return __result;", System.StringComparison.Ordinal));
        Assert.Contains("__result.Value = map(source.Value);", toStruct);
        Assert.Contains("__result.Value = source.Value != null ? map(source.Value) : default!;", toAny);
    }

    [Fact]
    public void GenericProfile_ConsumerMapperNamedX_InheritedLambdaRenamed()
    {
        var result = RunGenerator(Source("""
                public class Base<T> { public List<T> All = new(); }
                public class BaseDto<T> { public List<T> All = new(); }
                public class Derived<T> : Base<T> { public int Id { get; set; } }
                public class DerivedDto<T> : BaseDto<T> { public int Id { get; set; } }
                [Forge]
                public static partial class Profiles
                {
                    [ForgeMethod(ShouldIncludeFields = true)]
                    public static partial BaseDto<TOut> ToBase<TIn, TOut>(Base<TIn> source, Func<TIn, TOut> map);
                }
                [Forge, ForgeIncludes(typeof(Profiles))]
                public static partial class Forges
                {
                    public static partial DerivedDto<B> ToDto<A, B>(Derived<A> source, Func<A, B> x);
                }
            """));

        AssertNoErrors(result);
        var generated = AssertGeneratedFiles(result, 2);
        Assert.Contains("source.All.Select(__x1 => x(__x1)).ToList()", generated);
    }

    [Fact]
    public void SameTypeValue_IsCopied_MapperNotCalled_FKF546()
    {
        // Same type wins over a mapper: Value is copied, so map is never called
        var result = RunGenerator(Source("""
                public class Box<T> { public T Value { get; set; } = default!; }
                [Forge]
                public static partial class Forges
                {
                    public static partial Box<T> Copy<T>(Box<T> source, Func<T, T> map);
                }
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("__result.Value = source.Value;", generated);
        Assert.Contains(result.Diagnostics, d => d.Id == "FKF546");
    }

    [Fact]
    public void KeywordParameterNames_NonGenericMethods_AreEscaped()
    {
        var result = RunGenerator(Source("""
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Src { public string Name { get; set; } = ""; public Address Home { get; set; } = new(); public List<Address> All { get; set; } = new(); }
                public class Dst { public string Name { get; set; } = ""; public AddressDto Home { get; set; } = new(); public List<AddressDto> All { get; set; } = new(); }
                [Forge]
                public static partial class Forges
                {
                    public static partial AddressDto ToAddress(Address @class);
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial Dst To(Src @event);
                    public static partial void Update(Src @event, Dst @base);
                    public static partial List<AddressDto> ToAll(List<Address> @in);
                }
            """));

        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        Assert.Contains("public static partial Dst To(Src @event)", generated);
        Assert.Contains("__result.Home = @event.Home != null ? ToAddress(@event.Home) : null;", generated);
        Assert.Contains("@base.Name = @event.Name;", generated);
        Assert.Contains("return Forges.To(@event);", generated);
        Assert.Contains("@in.Select(x => ToAddress(x))", generated);
    }
}
