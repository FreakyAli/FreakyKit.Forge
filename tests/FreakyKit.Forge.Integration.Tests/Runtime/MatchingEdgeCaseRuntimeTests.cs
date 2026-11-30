using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// Member-matching edge cases where the generated code used to fail to compile or read the wrong member:
/// multi-hop flattening into value types, inaccessible getters on a flattening path, using aliases in
/// partial forge classes, inherited read-only destination members, <c>[ForgeMap]</c> renames with
/// flattening on, <c>[InternalsVisibleTo]</c>, and dictionary-to-object members that can't be set.
/// </summary>
public sealed class MatchingEdgeCaseRuntimeTests : RuntimeScenarioTestBase
{
    [Fact]
    public void MultiHopFlattening_IntoValueAndReferenceTypes_WorksInMethodAndExpression()
    {
        // ABCount ← source.A?.B?.Count (int leaf), ABName ← source.A?.B?.Name (string leaf). The expression
        // form guards each hop separately; a null hop yields the destination's default.
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class B { public int Count { get; set; } public string Name { get; set; } = ""; }
                public class A { public B? B { get; set; } }
                public class Source { public A? A { get; set; } }
                public class Dest { public int ABCount { get; set; } public string? ABName { get; set; } }

                [Forge]
                public static partial class Forges
                {
                    [ForgeMethod(AllowFlattening = true, GenerateExpression = true)]
                    public static partial Dest ToDest(Source source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var viaExpr = Forges.ToDestExpression.Compile();
                        string Show(Source s)
                        {
                            var m = Forges.ToDest(s);
                            var e = viaExpr(s);
                            return $"{m.ABCount}/{m.ABName ?? "null"}/{e.ABCount}/{e.ABName ?? "null"}";
                        }
                        return string.Join("|",
                            Show(new Source { A = new A { B = new B { Count = 5, Name = "x" } } }),
                            Show(new Source { A = new A() }),
                            Show(new Source()));
                    }
                }
            }
            """);
        Assert.Equal("5/x/5/x|0/null/0/null|0/null/0/null", result);
    }

    [Fact]
    public void Flattening_SkipsPathsThroughInaccessibleGetters()
    {
        // `Address` is public but its getter is protected: the generated code can't read source.Address,
        // so AddressCity isn't flattened (FKF100) instead of producing code that doesn't compile.
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Address { public string City { get; set; } = ""; }
                public class Source
                {
                    public Address Address { protected get; set; } = new();
                    public string Name { get; set; } = "";
                }
                public class Dest { public string AddressCity { get; set; } = "unset"; public string Name { get; set; } = ""; }

                [Forge]
                public static partial class Forges
                {
                    [ForgeMethod(AllowFlattening = true, GenerateExpression = true)]
                    public static partial Dest ToDest(Source source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var d = Forges.ToDest(new Source { Address = new Address { City = "Oslo" }, Name = "Kim" });
                        return $"{d.Name}|{d.AddressCity}";
                    }
                }
            }
            """);
        Assert.Equal("Kim|unset", result);
    }

    [Fact]
    public void PartialForgeClass_WithConflictingUsingAliasesInEachFile_Compiles()
    {
        // Each file may define `Local` differently. Copying both aliases into the generated file was CS1537.
        var result = RunScenario(new[]
        {
            """
            using FreakyKit.Forge;
            using Local = System.String;
            namespace S
            {
                public class Source { public string Name { get; set; } = ""; }
                public class Dest { public string Name { get; set; } = ""; }

                [Forge]
                public static partial class Forges
                {
                    public static partial Dest ToDest(Source source);
                    public static Local Label(Local value) => "[" + value + "]";
                }

                public static class Scenario
                {
                    public static string Run() => Forges.Label(Forges.ToDest(new Source { Name = "Kim" }).Name) + Forges.Twice(2);
                }
            }
            """,
            """
            using Local = System.Int32;
            namespace S
            {
                public static partial class Forges
                {
                    public static Local Twice(Local value) => value * 2;
                }
            }
            """,
        });
        Assert.Equal("[Kim]4", result);
    }

    [Fact]
    public void InheritedReadOnlyDestinationMembers_AreNotAssigned()
    {
        // Id is get-only and Version has a private setter, both declared on the base class. Assigning
        // the get-only one was CS0200 in the generated code.
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Source { public int Id { get; set; } public int Version { get; set; } public string Name { get; set; } = ""; }
                public class DestBase
                {
                    public int Id { get; } = 42;
                    public int Version { get; private set; } = 1;
                }
                public class Dest : DestBase { public string Name { get; set; } = ""; }

                [Forge]
                public static partial class Forges
                {
                    public static partial Dest ToDest(Source source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var d = Forges.ToDest(new Source { Id = 7, Version = 9, Name = "Kim" });
                        return $"{d.Id}|{d.Version}|{d.Name}";
                    }
                }
            }
            """);
        Assert.Equal("42|1|Kim", result);
    }

    [Fact]
    public void ForgeMapRename_IsNotUndoneByFlattening()
    {
        // [ForgeMap("Title")] sends source.Name to Title. With flattening on, dest Name must not be
        // filled from source.Name as a "one-segment flattening path".
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Source { [ForgeMap("Title")] public string Name { get; set; } = ""; }
                public class Dest { public string Title { get; set; } = ""; public string Name { get; set; } = "unset"; }

                [Forge]
                public static partial class Forges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial Dest ToDest(Source source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var d = Forges.ToDest(new Source { Name = "Kim" });
                        return $"{d.Title}|{d.Name}";
                    }
                }
            }
            """);
        Assert.Equal("Kim|unset", result);
    }

    [Fact]
    public void InternalMembers_OfAnAssemblyGrantingInternalsVisibleTo_AreMapped()
    {
        const string library = """
            [assembly: System.Runtime.CompilerServices.InternalsVisibleTo("$SCENARIO_ASSEMBLY$")]
            namespace Lib
            {
                public class Person
                {
                    public string Name { get; set; } = "";
                    internal int Age { get; set; }
                    public static Person Create(string name, int age) => new() { Name = name, Age = age };
                }
                public class Record
                {
                    public string Name { get; set; } = "";
                    public int Age { get; internal set; }
                }
            }
            """;
        var result = RunScenario(new[]
        {
            """
            using FreakyKit.Forge;
            namespace S
            {
                public class PersonDto { public string Name { get; set; } = ""; public int Age { get; set; } }

                [Forge]
                public static partial class Forges
                {
                    public static partial PersonDto ToDto(Lib.Person source);
                    public static partial Lib.Record ToRecord(PersonDto source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var dto = Forges.ToDto(Lib.Person.Create("Kim", 30));
                        var record = Forges.ToRecord(dto);
                        return $"{dto.Name}|{dto.Age}|{record.Age}";
                    }
                }
            }
            """,
        }, library);
        Assert.Equal("Kim|30|30", result);
    }

    [Fact]
    public void DictionaryToObject_SkipsMembersThatCantBeSetAfterConstruction()
    {
        // The method assigns after `new Settings()`, so get-only and init-only members keep their
        // initial values (FKF703 warning) instead of generating CS0200/CS8852.
        var result = RunScenario("""
            using FreakyKit.Forge;
            using System.Collections.Generic;
            namespace S
            {
                public class Settings
                {
                    public string Theme { get; init; } = "light";
                    public int Id { get; } = 7;
                    public int Retries { get; set; }
                }

                [Forge]
                public static partial class Forges
                {
                    [ForgeMethod]
                    [ForgeDictionary(MissingKey = MissingKeyPolicy.UseDefault)]
                    public static partial Settings FromDict(Dictionary<string, object> dict);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var s = Forges.FromDict(new Dictionary<string, object> { ["Theme"] = "dark", ["Id"] = 1, ["Retries"] = 3 });
                        return $"{s.Theme}|{s.Id}|{s.Retries}";
                    }
                }
            }
            """);
        Assert.Equal("light|7|3", result);
    }
}
