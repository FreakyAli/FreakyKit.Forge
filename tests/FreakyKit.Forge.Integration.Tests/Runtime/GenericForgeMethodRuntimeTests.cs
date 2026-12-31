using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// Generic forge methods compile, run, and call the mapper argument for every payload value: a wrapper with a
/// payload member, list and dictionary; a record built through its constructor; a collection projection; the
/// generic extension forwarder; a null payload; and a generic after-hook.
/// </summary>
public sealed class GenericForgeMethodRuntimeTests : RuntimeScenarioTestBase
{
    private const string Types = """
        public class Person { public string Name { get; set; } = ""; }
        public class PersonDto { public string Name { get; set; } = ""; }
        public class Order { public int Id { get; set; } }
        public class OrderDto { public int Id { get; set; } }
        public class ApiResponse<T>
        {
            public int Status { get; set; }
            public T? Data { get; set; }
            public List<T> Items { get; set; } = new();
            public Dictionary<string, T> ByKey { get; set; } = new();
        }
        public record Result<T>(bool Ok, T Value);
        """;

    [Fact]
    public void Wrapper_OneDeclaration_ServesEveryPayloadType()
    {
        var result = RunScenario($$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using FreakyKit.Forge;
            namespace S
            {
            {{Types}}
                [Forge]
                public static partial class Mappers
                {
                    public static partial PersonDto ToDto(Person source);
                    public static partial OrderDto ToOrderDto(Order source);
                    public static partial ApiResponse<TOut> ToResponse<TIn, TOut>(ApiResponse<TIn> source, Func<TIn, TOut> map);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var people = new ApiResponse<Person>
                        {
                            Status = 200,
                            Data = new Person { Name = "Ann" },
                            Items = { new Person { Name = "Bo" }, new Person { Name = "Cy" } },
                            ByKey = { ["x"] = new Person { Name = "Di" } },
                        };
                        var orders = new ApiResponse<Order> { Status = 201, Data = new Order { Id = 7 } };

                        ApiResponse<PersonDto> p = Mappers.ToResponse(people, Mappers.ToDto);
                        ApiResponse<OrderDto> o = orders.ToResponse(Mappers.ToOrderDto);
                        var upper = people.ToResponse(x => x.Name.ToUpperInvariant());

                        return string.Join("|",
                            p.Status, p.Data!.Name, string.Join(",", p.Items.Select(i => i.Name)), p.ByKey["x"].Name,
                            o.Status, o.Data!.Id,
                            upper.Data, string.Join(",", upper.Items));
                    }
                }
            }
            """);
        Assert.Equal("200|Ann|Bo,Cy|Di|201|7|ANN|BO,CY", result);
    }

    [Fact]
    public void NullPayload_IsNotPassedToMapper()
    {
        var result = RunScenario($$"""
            using System;
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace S
            {
            {{Types}}
                [Forge]
                public static partial class Mappers
                {
                    public static partial ApiResponse<TOut> ToResponse<TIn, TOut>(ApiResponse<TIn> source, Func<TIn, TOut> map);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        int calls = 0;
                        var r = Mappers.ToResponse(new ApiResponse<Person> { Status = 404 },
                            (Person x) => { calls++; return new PersonDto { Name = x.Name }; });
                        return $"{r.Status}|{(r.Data == null ? "null" : "set")}|{calls}";
                    }
                }
            }
            """);
        Assert.Equal("404|null|0", result);
    }

    [Fact]
    public void Record_CollectionProjection_AndGenericHook()
    {
        var result = RunScenario($$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using FreakyKit.Forge;
            namespace S
            {
            {{Types}}
                [Forge]
                public static partial class Mappers
                {
                    public static partial PersonDto ToDto(Person source);

                    public static partial Result<TOut> ToResult<TIn, TOut>(Result<TIn> source, Func<TIn, TOut> map);

                    public static partial List<TOut> MapAll<TIn, TOut>(List<TIn> source, Func<TIn, TOut> map);

                    public static partial ApiResponse<TOut> ToResponse<TIn, TOut>(ApiResponse<TIn> source, Func<TIn, TOut> map);
                    static partial void OnAfterToResponse<TIn, TOut>(ApiResponse<TIn> source, ApiResponse<TOut> result);
                    static partial void OnAfterToResponse<TIn, TOut>(ApiResponse<TIn> source, ApiResponse<TOut> result)
                        => result.Status += 1000;
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var r = Mappers.ToResult(new Result<Person>(true, new Person { Name = "Ann" }), Mappers.ToDto);
                        var all = Mappers.MapAll(new List<Person> { new() { Name = "Bo" }, new() { Name = "Cy" } }, Mappers.ToDto);
                        var hooked = Mappers.ToResponse(new ApiResponse<int> { Status = 1, Data = 21 }, (int n) => n * 2);
                        return $"{r.Ok}|{r.Value.Name}|{string.Join(",", all.Select(a => a.Name))}|{hooked.Status}|{hooked.Data}";
                    }
                }
            }
            """);
        Assert.Equal("True|Ann|Bo,Cy|1001|42", result);
    }

    [Fact]
    public void GenericUpdate_AndNullFallbackOnGenericPayload()
    {
        var result = RunScenario($$"""
            using System;
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace S
            {
            {{Types}}
                public class Box<T> { public int Version { get; set; } public T? Value { get; set; } }
                public class Holder<T> { [ForgeMap("Value", NullFallback = NullFallback.DefaultConstruct)] public T Value { get; set; } = default!; }

                [Forge]
                public static partial class Mappers
                {
                    public static partial PersonDto ToDto(Person source);
                    public static partial void Apply<TIn, TOut>(Box<TIn> source, Box<TOut> dest, Func<TIn, TOut> map);
                    public static partial Holder<TOut> ToHolder<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map) where TOut : new();
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var target = new Box<PersonDto> { Version = 1 };
                        Mappers.Apply(new Box<Person> { Version = 2, Value = new Person { Name = "Ann" } }, target, Mappers.ToDto);
                        var viaExtension = new Box<int>();
                        new Box<int> { Version = 3, Value = 20 }.Apply(viaExtension, (int n) => n + 1);
                        var empty = Mappers.ToHolder(new Box<Person>(), Mappers.ToDto);
                        return $"{target.Version}|{target.Value!.Name}|{viaExtension.Version}|{viaExtension.Value}|{(empty.Value == null ? "null" : "new:" + empty.Value.Name.Length)}";
                    }
                }
            }
            """);
        Assert.Equal("2|Ann|3|21|new:0", result);
    }

    [Fact]
    public void GenericForgeIncludesProfile_InheritedByClosedAndGenericConsumers()
    {
        var result = RunScenario($$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using FreakyKit.Forge;
            namespace S
            {
            {{Types}}
                public class Meta { public string Author { get; set; } = ""; }
                public class Envelope<T> { public Meta Meta { get; set; } = new(); public T? Body { get; set; } }
                public class EnvelopeDto<T> { public string MetaAuthor { get; set; } = ""; public T? Body { get; set; } }
                public class PersonEnvelope : Envelope<Person> { public string Channel { get; set; } = ""; }
                public class PersonEnvelopeDto : EnvelopeDto<Person> { public string Channel { get; set; } = ""; }

                public class Page<T> { public T First = default!; public List<T> Rows = new(); }
                public class PageDto<T> { public T First = default!; public List<T> Rows = new(); }
                public class SearchPage<T> : Page<T> { public string Query { get; set; } = ""; }
                public class SearchPageDto<T> : PageDto<T> { public string Query { get; set; } = ""; }

                [Forge]
                public static partial class Profiles
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial EnvelopeDto<T> ToEnvelope<T>(Envelope<T> source);

                    [ForgeMethod(ShouldIncludeFields = true)]
                    public static partial PageDto<TOut> ToPage<TIn, TOut>(Page<TIn> source, Func<TIn, TOut> map);
                }

                [Forge, ForgeIncludes(typeof(Profiles))]
                public static partial class Mappers
                {
                    public static partial PersonDto ToDto(Person source);
                    public static partial PersonEnvelopeDto ToEnvelopeDto(PersonEnvelope source);
                    public static partial SearchPageDto<B> ToSearch<A, B>(SearchPage<A> page, Func<A, B> convert);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var env = Mappers.ToEnvelopeDto(new PersonEnvelope
                        {
                            Meta = new Meta { Author = "Eve" }, Body = new Person { Name = "Ann" }, Channel = "web",
                        });
                        var search = new SearchPage<int> { Query = "q", First = 1, Rows = { 2, 3 } }
                            .ToSearch((int n) => "#" + n);
                        return $"{env.MetaAuthor}|{env.Body!.Name}|{env.Channel}|{search.Query}|{search.First}|{string.Join(",", search.Rows)}";
                    }
                }
            }
            """);
        Assert.Equal("Eve|Ann|web|q|#1|#2,#3", result);
    }

    [Fact]
    public void EdgeCases_KeywordNames_ClashingTemporaries_UninferableForwarder_NullableInput_RenamedHook_ConditionOverload()
    {
        var result = RunScenario("""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using FreakyKit.Forge;
            namespace S
            {
                public class Box<T> { public int Id { get; set; } public T Value { get; set; } = default!; public List<T> All { get; set; } = new(); }
                public class Tag<T> { public int Id { get; set; } }
                public class In<T> where T : struct { public T? Value { get; set; } }
                public class Out<T> { public T Value { get; set; } = default!; }
                public class SrcBase { public int Score { get; set; } }
                public class Src : SrcBase { }
                public class Dst { [ForgeMap("Score", Condition = "Keep")] public int Score { get; set; } = -1; }

                [Forge]
                public static partial class Mappers
                {
                    public static partial Box<@out> Map<@in, @out>(Box<@in> @event, Func<@in, @out> @class) where @in : class;
                    public static partial Box<TOut> MapX<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> x);
                    public static partial Tag<TOut> Relabel<TIn, TOut>(Tag<TIn> source);
                    public static partial Out<TOut> FromNullable<TIn, TOut>(In<TIn> source, Func<TIn?, TOut> map) where TIn : struct;
                    public static partial Dst ToDst(Src source);

                    static partial void OnAfterMapX<B, A>(Box<A> source, Box<B> result);
                    static partial void OnAfterMapX<B, A>(Box<A> source, Box<B> result) => result.Id = 99;

                    internal static bool Keep(SrcBase source) => source.Score > 0;
                    internal static int Keep(Src source) => throw new InvalidOperationException("wrong overload");
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var words = new Box<string> { Id = 1, Value = "a", All = { "b", "c" } };
                        var upper = Mappers.Map(words, s => s.ToUpperInvariant());
                        var lengths = words.MapX(s => s.Length);
                        Tag<string> tag = new Tag<int> { Id = 5 }.Relabel<int, string>();
                        var none = Mappers.FromNullable(new In<int>(), v => v ?? throw new InvalidOperationException("null passed"));
                        var some = Mappers.FromNullable(new In<int> { Value = 4 }, v => v!.Value * 10);
                        var kept = Mappers.ToDst(new Src { Score = 3 });
                        var skipped = Mappers.ToDst(new Src { Score = 0 });

                        return string.Join("|",
                            upper.Id, upper.Value, string.Join(",", upper.All),
                            lengths.Id, lengths.Value, string.Join(",", lengths.All),
                            tag.Id, none.Value, some.Value, kept.Score, skipped.Score);
                    }
                }
            }
            """);
        Assert.Equal("1|A|B,C|99|1|1,1|5|0|40|3|-1", result);
    }
}
