using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// Features combined the way real projects combine them. Each test runs the generated code and checks
/// the values that come out — combinations are where generators break in ways single-feature tests miss.
/// </summary>
public sealed class CombinationRuntimeTests : RuntimeScenarioTestBase
{
    private const string AddressTypes = """
                public class Address    { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
        """;

    [Fact]
    public void Nested_WithNullFallbackDefaultConstruct()
    {
        var result = RunScenario($$"""
            using FreakyKit.Forge;
            namespace S
            {
            {{AddressTypes}}
                public class Person { public Address? Home { get; set; } }
                public class PersonDto
                {
                    [ForgeMap("Home", NullFallback = NullFallback.DefaultConstruct)]
                    public AddressDto Home { get; set; } = null!;
                }

                [Forge]
                public static partial class Forges
                {
                    public static partial AddressDto ToAddressDto(Address source);
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial PersonDto ToDto(Person source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var dto = Forges.ToDto(new Person { Home = null });
                        return $"{dto.Home != null}|{dto.Home?.City == ""}";
                    }
                }
            }
            """);
        Assert.Equal("True|True", result);
    }

    [Fact]
    public void CollectionOfNested_NullListAndElements()
    {
        var result = RunScenario($$"""
            using System.Collections.Generic;
            using System.Linq;
            using FreakyKit.Forge;
            namespace S
            {
            {{AddressTypes}}
                public class Person    { public List<Address>? Homes { get; set; } }
                public class PersonDto { public List<AddressDto>? Homes { get; set; } }

                [Forge]
                public static partial class Forges
                {
                    public static partial AddressDto ToAddressDto(Address source);
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial PersonDto ToDto(Person source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var full = Forges.ToDto(new Person { Homes = new() { new() { City = "X" }, new() { City = "Y" } } });
                        var none = Forges.ToDto(new Person { Homes = null });
                        return $"{string.Join(",", full.Homes!.Select(h => h.City))}|{none.Homes == null}";
                    }
                }
            }
            """);
        Assert.Equal("X,Y|True", result);
    }

    [Fact]
    public void ArrayAndHashSetAndImmutable_Materializers()
    {
        var result = RunScenario("""
            using System.Collections.Generic;
            using System.Collections.Immutable;
            using System.Linq;
            using FreakyKit.Forge;
            namespace S
            {
                public class Item    { public int N { get; set; } }
                public class ItemDto { public int N { get; set; } }
                public class Bag    { public List<Item> A { get; set; } = new(); public List<Item> B { get; set; } = new(); public List<Item> C { get; set; } = new(); }
                public class BagDto { public ItemDto[] A { get; set; } = []; public HashSet<int> B { get; set; } = new(); public ImmutableList<ItemDto> C { get; set; } = ImmutableList<ItemDto>.Empty; }

                [Forge]
                public static partial class Forges
                {
                    public static partial ItemDto ToItem(Item source);
                    [ForgeConverter] public static int ItemToInt(Item item) => item.N * 10;
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial BagDto ToDto(Bag source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var items = new List<Item> { new() { N = 1 }, new() { N = 2 } };
                        var dto = Forges.ToDto(new Bag { A = items, B = items, C = items });
                        return $"{string.Join(",", dto.A.Select(x => x.N))}|{string.Join(",", dto.B.OrderBy(x => x))}|{string.Join(",", dto.C.Select(x => x.N))}";
                    }
                }
            }
            """);
        Assert.Equal("1,2|10,20|1,2", result);
    }

    [Fact]
    public void UpdateMethod_WithNestedAndHooks()
    {
        var result = RunScenario($$"""
            using FreakyKit.Forge;
            namespace S
            {
            {{AddressTypes}}
                public class Person    { public string Name { get; set; } = ""; public Address? Home { get; set; } }
                public class PersonDto { public string Name { get; set; } = ""; public AddressDto? Home { get; set; } public int Updates { get; set; } }

                [Forge]
                public static partial class Forges
                {
                    public static partial AddressDto ToAddressDto(Address source);
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial void Apply(Person source, PersonDto existing);

                    static partial void OnAfterApply(Person source, PersonDto existing);
                    static partial void OnAfterApply(Person source, PersonDto existing) => existing.Updates++;
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var target = new PersonDto { Name = "old" };
                        Forges.Apply(new Person { Name = "new", Home = new Address { City = "Lima" } }, target);
                        var cityAfterFirst = target.Home?.City ?? "<null>";
                        Forges.Apply(new Person { Name = "newer", Home = null }, target);
                        return $"{cityAfterFirst}|{target.Name}|{target.Home == null}|{target.Updates}";
                    }
                }
            }
            """);
        // The first call forges Home; without IgnoreIfNull, the second call's null nested source clears it.
        Assert.Equal("Lima|newer|True|2", result);
    }

    [Fact]
    public void ForgeIncludes_WithUpdateMethod()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Owner      { public string Name { get; set; } = ""; }
                public class BaseEntity { public int Id { get; set; } public Owner Owner { get; set; } = new(); }
                public class BaseDto    { public int Id { get; set; } public string OwnerName { get; set; } = ""; }
                public class Person : BaseEntity { public string Name { get; set; } = ""; }
                public class PersonDto : BaseDto  { public string Name { get; set; } = ""; }

                // Only the profile flattens Owner.Name, so OwnerName is set only if its assignments are merged.
                [Forge]
                public static partial class BaseForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial void ApplyBase(BaseEntity source, BaseDto target);
                }

                [Forge]
                [ForgeIncludes(typeof(BaseForges))]
                public static partial class PersonForges { public static partial void Apply(Person source, PersonDto target); }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var dto = new PersonDto();
                        PersonForges.Apply(new Person { Id = 5, Name = "Kai", Owner = new Owner { Name = "ops" } }, dto);
                        return $"{dto.Id}|{dto.Name}|{dto.OwnerName}";
                    }
                }
            }
            """);
        Assert.Equal("5|Kai|ops", result);
    }

    [Fact]
    public void ForgeIncludes_ConstructorProvidesInheritedMember()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class BaseEntity { public int Id { get; set; } }
                public class BaseDto    { public int Id { get; set; } }
                public class Person : BaseEntity { public string Name { get; set; } = ""; }
                public class PersonDto : BaseDto
                {
                    public PersonDto(int id) { Id = id * 100; }
                    public string Name { get; set; } = "";
                }

                [Forge] public static partial class BaseForges { public static partial BaseDto ToBase(BaseEntity source); }

                [Forge]
                [ForgeIncludes(typeof(BaseForges))]
                public static partial class PersonForges { public static partial PersonDto ToDto(Person source); }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var dto = PersonForges.ToDto(new Person { Id = 3, Name = "Ana" });
                        return $"{dto.Id}|{dto.Name}";
                    }
                }
            }
            """);
        // The constructor sets Id; the inherited "Id = source.Id" assignment is skipped (FKF540).
        Assert.Equal("300|Ana", result);
    }

    [Fact]
    public void Expression_MatchesImperative_ForNestedAndCollection()
    {
        var result = RunScenario($$"""
            using System.Collections.Generic;
            using System.Linq;
            using FreakyKit.Forge;
            namespace S
            {
            {{AddressTypes}}
                public class Person    { public string Name { get; set; } = ""; public Address? Home { get; set; } public List<Address> Past { get; set; } = new(); }
                public class PersonDto { public string Name { get; set; } = ""; public AddressDto? Home { get; set; } public List<AddressDto> Past { get; set; } = new(); }

                [Forge]
                public static partial class Forges
                {
                    public static partial AddressDto ToAddressDto(Address source);
                    [ForgeMethod(AllowNestedForging = true, GenerateExpression = true)]
                    public static partial PersonDto ToDto(Person source);
                }

                public static class Scenario
                {
                    static string Show(PersonDto d) => $"{d.Name}/{d.Home?.City ?? "-"}/{string.Join("+", d.Past.Select(p => p.City))}";

                    public static string Run()
                    {
                        var compiled = Forges.ToDtoExpression.Compile();
                        var inputs = new[]
                        {
                            new Person { Name = "A", Home = new Address { City = "H" }, Past = new() { new() { City = "P1" }, new() { City = "P2" } } },
                            new Person { Name = "B", Home = null, Past = new() },
                        };
                        return string.Join(" ; ", inputs.Select(p => Show(Forges.ToDto(p)) == Show(compiled(p)) ? "same:" + Show(compiled(p)) : "DIFF:" + Show(Forges.ToDto(p)) + " vs " + Show(compiled(p))));
                    }
                }
            }
            """);
        Assert.Equal("same:A/H/P1+P2 ; same:B/-/", result);
    }

    [Fact]
    public void Polymorphic_TargetsFromForgeUses_WithBaseFallbackArm()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Animal { public string Name { get; set; } = ""; }
                public class Dog : Animal { public string Breed { get; set; } = ""; }
                public class AnimalDto { public string Name { get; set; } = ""; }
                public class DogDto : AnimalDto { public string Breed { get; set; } = ""; }

                [Forge] public static partial class DogForges { public static partial DogDto MapDog(Dog source); }

                [Forge]
                [ForgeUses(typeof(DogForges))]
                public static partial class AnimalForges
                {
                    public static partial AnimalDto MapBase(Animal source);

                    [ForgePolymorphic(typeof(Dog), "MapDog")]
                    [ForgePolymorphic(typeof(Animal), nameof(MapBase))]
                    public static partial AnimalDto MapAny(Animal source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var dog = AnimalForges.MapAny(new Dog { Name = "Rex", Breed = "Lab" });
                        var plain = AnimalForges.MapAny(new Animal { Name = "Generic" });
                        return $"{dog.GetType().Name}|{plain.GetType().Name}:{plain.Name}";
                    }
                }
            }
            """);
        Assert.Equal("DogDto|AnimalDto:Generic", result);
    }

    [Fact]
    public void InitOnly_WithNestedForging()
    {
        var result = RunScenario($$"""
            using FreakyKit.Forge;
            namespace S
            {
            {{AddressTypes}}
                public class Person    { public string Name { get; set; } = ""; public Address Home { get; set; } = new(); }
                public class PersonDto { public string Name { get; init; } = ""; public AddressDto? Home { get; init; } }

                [Forge]
                public static partial class Forges
                {
                    public static partial AddressDto ToAddressDto(Address source);
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial PersonDto ToDto(Person source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var dto = Forges.ToDto(new Person { Name = "Ola", Home = new Address { City = "Bergen" } });
                        return $"{dto.Name}|{dto.Home!.City}";
                    }
                }
            }
            """);
        Assert.Equal("Ola|Bergen", result);
    }

    [Fact]
    public void Fields_And_PrivateMethods()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Source { public string Name = ""; public int Age; }
                public class Dest   { public string Name = ""; public int Age; }

                [Forge(ShouldIncludePrivate = true)]
                public static partial class Forges
                {
                    [ForgeMethod(ShouldIncludeFields = true)]
                    private static partial Dest ToDest(Source source);

                    public static Dest Map(Source s) => ToDest(s);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var d = Forges.Map(new Source { Name = "Fi", Age = 9 });
                        return $"{d.Name}|{d.Age}";
                    }
                }
            }
            """);
        Assert.Equal("Fi|9", result);
    }

    [Fact]
    public void NullableValueToNonNullable_WithoutDefault_ThrowsOnNull()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Source { public int? Age { get; set; } }
                public class Dest   { public int Age { get; set; } }

                [Forge]
                public static partial class Forges { public static partial Dest ToDest(Source source); }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var ok = Forges.ToDest(new Source { Age = 5 }).Age;
                        try { Forges.ToDest(new Source { Age = null }); return $"{ok}|no throw"; }
                        catch (System.InvalidOperationException) { return $"{ok}|threw"; }
                    }
                }
            }
            """);
        // FKF201 warns about this at build time: .Value on a null int? throws.
        Assert.Equal("5|threw", result);
    }

    [Fact]
    public void EnumByName_InsideNestedCollection()
    {
        var result = RunScenario("""
            using System.Collections.Generic;
            using System.Linq;
            using FreakyKit.Forge;
            namespace S
            {
                public enum Level { Low, High }
                public enum LevelDto { High, Low }
                public class Task    { public Level Level { get; set; } }
                public class TaskDto { public LevelDto Level { get; set; } }
                public class Board    { public List<Task> Tasks { get; set; } = new(); }
                public class BoardDto { public List<TaskDto> Tasks { get; set; } = new(); }

                [Forge]
                public static partial class Forges
                {
                    [ForgeMethod(MappingStrategy = ForgeMapping.ByName)]
                    public static partial TaskDto ToTask(Task source);
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial BoardDto ToBoard(Board source);
                }

                public static class Scenario
                {
                    public static string Run() =>
                        string.Join(",", Forges.ToBoard(new Board { Tasks = new() { new() { Level = Level.Low }, new() { Level = Level.High } } }).Tasks.Select(t => t.Level));
                }
            }
            """);
        Assert.Equal("Low,High", result);
    }

    [Fact]
    public void ExplicitMode_OnlyMarkedMethodsGenerated_NestedStillWorks()
    {
        var result = RunScenario($$"""
            using FreakyKit.Forge;
            namespace S
            {
            {{AddressTypes}}
                public class Person    { public Address Home { get; set; } = new(); }
                public class PersonDto { public AddressDto Home { get; set; } = new(); }

                [Forge(Mode = ForgeMode.Explicit)]
                public static partial class Forges
                {
                    [ForgeMethod]
                    public static partial AddressDto ToAddressDto(Address source);
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial PersonDto ToDto(Person source);

                    // Forge-eligible shape but no [ForgeMethod]: explicit mode must leave it to this hand-written
                    // body. If the generator forged it anyway, it would be a second implementation (CS0757)
                    // and the scenario would not build.
                    public static partial PersonDto ToDtoByHand(Person source);
                    public static partial PersonDto ToDtoByHand(Person source) => new() { Home = new AddressDto { City = "hand" } };
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var person = new Person { Home = new Address { City = "Turku" } };
                        return $"{Forges.ToDto(person).Home.City}|{Forges.ToDtoByHand(person).Home.City}";
                    }
                }
            }
            """);
        Assert.Equal("Turku|hand", result);
    }

    [Fact]
    public void Flattening_ThroughInheritedProperties()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class AddressBase { public string City { get; set; } = ""; }
                public class Address : AddressBase { public string Zip { get; set; } = ""; }
                public class EntityBase { public Address Address { get; set; } = new(); }
                public class Customer : EntityBase { }
                public class CustomerDto { public string AddressCity { get; set; } = ""; public string AddressZip { get; set; } = ""; }

                [Forge]
                public static partial class Forges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial CustomerDto ToDto(Customer source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var c = new Customer(); c.Address.City = "Oslo"; c.Address.Zip = "0150";
                        var dto = Forges.ToDto(c);
                        return $"{dto.AddressCity}|{dto.AddressZip}";
                    }
                }
            }
            """);
        Assert.Equal("Oslo|0150", result);
    }

    [Fact]
    public void Flattening_SelfReferentialPath()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Node    { public string Name { get; set; } = ""; public Node? Parent { get; set; } }
                public class NodeDto { public string Name { get; set; } = ""; public string? ParentName { get; set; } public string? ParentParentName { get; set; } }

                [Forge]
                public static partial class Forges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial NodeDto ToDto(Node source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var leaf = new Node { Name = "leaf", Parent = new Node { Name = "mid", Parent = new Node { Name = "root" } } };
                        var orphan = new Node { Name = "solo" };
                        var a = Forges.ToDto(leaf);
                        var b = Forges.ToDto(orphan);
                        return $"{a.ParentName}|{a.ParentParentName}|{b.ParentName ?? "-"}|{b.ParentParentName ?? "-"}";
                    }
                }
            }
            """);
        Assert.Equal("mid|root|-|-", result);
    }

    [Fact]
    public void Flattening_ValueTypeLeafThroughNullableReference_MethodAndExpression()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Address { public int ZipCode { get; set; } public string City { get; set; } = ""; }
                public class Person  { public Address? Address { get; set; } }
                public class PersonDto { public int AddressZipCode { get; set; } public int? AddressZipCodeOrNull { get; set; } public string AddressCity { get; set; } = ""; }

                [Forge]
                public static partial class Forges
                {
                    [ForgeMethod(AllowFlattening = true, GenerateExpression = true)]
                    public static partial PersonDto ToDto(Person source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var compiled = Forges.ToDtoExpression.Compile();
                        var full = new Person { Address = new Address { ZipCode = 1234, City = "Graz" } };
                        var none = new Person { Address = null };
                        string Show(PersonDto d) => $"{d.AddressZipCode}/{d.AddressCity ?? "<null>"}";
                        return $"{Show(Forges.ToDto(full))}|{Show(compiled(full))}|{Show(Forges.ToDto(none))}|{Show(compiled(none))}";
                    }
                }
            }
            """);
        Assert.Equal("1234/Graz|1234/Graz|0/<null>|0/<null>", result);
    }
}
