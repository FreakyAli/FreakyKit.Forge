using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// Runs every recipe from docs/patterns.md and checks what the generated code actually does.
/// If a pattern changes in the docs, change it here too — these tests are the proof the docs work.
/// <para>
/// Recipe 10 (EF Core projection) is checked here by compiling the expression and comparing it with the
/// imperative method; translation to SQL against a real provider is covered by
/// tests/FreakyKit.Forge.EFCore.Tests. Recipe 13's build-time drift errors are checked by asserting the
/// scenario fails to build.
/// </para>
/// </summary>
public sealed class PatternRuntimeTests : RuntimeScenarioTestBase
{
    // 1. Basic property mapping — static method and the generated extension method
    [Fact]
    public void Pattern01_BasicMapping_AndExtensionMethod()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Person    { public string Name { get; set; } = ""; public int Age { get; set; } }
                public class PersonDto { public string Name { get; set; } = ""; public int Age { get; set; } }

                [Forge]
                public static partial class PersonForges
                {
                    public static partial PersonDto ToDto(Person source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var person = new Person { Name = "Ada", Age = 36 };
                        var dto = PersonForges.ToDto(person);
                        var dto2 = person.ToDto();
                        return $"{dto.Name}|{dto.Age}|{dto2.Name}|{dto2.Age}";
                    }
                }
            }
            """);
        Assert.Equal("Ada|36|Ada|36", result);
    }

    // 2. Rename properties with [ForgeMap]
    [Fact]
    public void Pattern02_ForgeMapRename()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Employee  { public string FullName { get; set; } = ""; }
                public class EmployeeDto { [ForgeMap("FullName")] public string DisplayName { get; set; } = ""; }

                [Forge]
                public static partial class EmployeeForges { public static partial EmployeeDto ToDto(Employee source); }

                public static class Scenario
                {
                    public static string Run() => EmployeeForges.ToDto(new Employee { FullName = "Grace Hopper" }).DisplayName;
                }
            }
            """);
        Assert.Equal("Grace Hopper", result);
    }

    // 3. Nested object mapping — including a null child
    [Fact]
    public void Pattern03_NestedObject_AndNullChild()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Address    { public string City { get; set; } = ""; public string Zip { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; public string Zip { get; set; } = ""; }
                public class Customer    { public string Name { get; set; } = ""; public Address? Home { get; set; } = new(); }
                public class CustomerDto { public string Name { get; set; } = ""; public AddressDto? Home { get; set; } = new(); }

                [Forge]
                public static partial class CustomerForges
                {
                    public static partial AddressDto ToAddressDto(Address source);
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial CustomerDto ToDto(Customer source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var withHome = CustomerForges.ToDto(new Customer { Name = "A", Home = new Address { City = "Oslo", Zip = "0150" } });
                        var noHome = CustomerForges.ToDto(new Customer { Name = "B", Home = null });
                        var copied = !ReferenceEquals(withHome.Home, null);
                        return $"{withHome.Name}|{withHome.Home!.City}|{withHome.Home.Zip}|{noHome.Home == null}|{copied}";
                    }
                }
            }
            """);
        Assert.Equal("A|Oslo|0150|True|True", result);
    }

    // 4. Flattening — including a null intermediate
    [Fact]
    public void Pattern04_Flattening_NullIntermediateGivesDefault()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Address { public string City { get; set; } = ""; public string Zip { get; set; } = ""; }
                public class Source  { public Address? Address { get; set; } = new(); }
                public class FlatDto { public string AddressCity { get; set; } = ""; public string AddressZip { get; set; } = ""; }

                [Forge]
                public static partial class FlatForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial FlatDto ToDto(Source source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var full = FlatForges.ToDto(new Source { Address = new Address { City = "Lagos", Zip = "100001" } });
                        var empty = FlatForges.ToDto(new Source { Address = null });
                        return $"{full.AddressCity}|{full.AddressZip}|{empty.AddressCity ?? "<null>"}";
                    }
                }
            }
            """);
        Assert.Equal("Lagos|100001|<null>", result);
    }

    // 5. Update (patch) with IgnoreIfNull
    [Fact]
    public void Pattern05_PatchUpdate_SkipsNulls()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class UpdateRequest { public string? Name { get; set; } public string? Email { get; set; } }
                public class User          { public string Name { get; set; } = ""; public string Email { get; set; } = ""; }

                [Forge]
                public static partial class UserForges
                {
                    [ForgeMethod(IgnoreIfNull = ForgePolicy.True)]
                    public static partial void ApplyUpdate(UpdateRequest source, User existing);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var user = new User { Name = "Old", Email = "old@example.com" };
                        UserForges.ApplyUpdate(new UpdateRequest { Name = "New", Email = null }, user);
                        return $"{user.Name}|{user.Email}";
                    }
                }
            }
            """);
        Assert.Equal("New|old@example.com", result);
    }

    // 6. Collection projection
    [Fact]
    public void Pattern06_CollectionProjection_NullAndElements()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            using System.Collections.Generic;
            using System.Linq;
            namespace S
            {
                public class Order    { public int Id { get; set; } }
                public class OrderDto { public int Id { get; set; } }

                [Forge]
                public static partial class OrderForges
                {
                    public static partial OrderDto ToDto(Order source);
                    public static partial List<OrderDto>? ToDtos(List<Order>? source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var dtos = OrderForges.ToDtos(new List<Order> { new() { Id = 1 }, new() { Id = 2 } })!;
                        var none = OrderForges.ToDtos(null);
                        return string.Join(",", dtos.Select(d => d.Id)) + "|" + (none == null);
                    }
                }
            }
            """);
        Assert.Equal("1,2|True", result);
    }

    // 7. Enum Cast vs ByName — values deliberately differ in order
    [Fact]
    public void Pattern07_EnumCastVsByName()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public enum SourceStatus { Active, Inactive, Pending }
                public enum DestStatus   { Pending, Active, Inactive }
                public class Source { public SourceStatus Status { get; set; } }
                public class Dest   { public DestStatus Status { get; set; } }

                [Forge]
                public static partial class StatusForges
                {
                    [ForgeMethod]
                    public static partial Dest ToDto(Source source);
                    [ForgeMethod(MappingStrategy = ForgeMapping.ByName)]
                    public static partial Dest ToDtoSafe(Source source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var src = new Source { Status = SourceStatus.Active };
                        return $"{StatusForges.ToDto(src).Status}|{StatusForges.ToDtoSafe(src).Status}";
                    }
                }
            }
            """);
        // Cast keeps the underlying value (0 → Pending); ByName keeps the name.
        Assert.Equal("Pending|Active", result);
    }

    // 8. Enum ↔ string, including DefaultValue fallback for an invalid string
    [Fact]
    public void Pattern08_EnumStringRoundTrip_AndFallback()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public enum OrderStatus { Unknown, Placed, Shipped }
                public class Order    { public OrderStatus Status { get; set; } }
                public class OrderDto { public string Status { get; set; } = ""; }
                public class SafeOrder
                {
                    [ForgeMap("Status", DefaultValue = OrderStatus.Unknown)]
                    public OrderStatus Status { get; set; }
                }

                [Forge]
                public static partial class OrderForges
                {
                    public static partial OrderDto ToDto(Order source);
                    public static partial Order FromDto(OrderDto source);
                    public static partial SafeOrder FromDtoSafe(OrderDto source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var text = OrderForges.ToDto(new Order { Status = OrderStatus.Shipped }).Status;
                        var back = OrderForges.FromDto(new OrderDto { Status = "Placed" }).Status;
                        var safe = OrderForges.FromDtoSafe(new OrderDto { Status = "garbage" }).Status;
                        return $"{text}|{back}|{safe}";
                    }
                }
            }
            """);
        Assert.Equal("Shipped|Placed|Unknown", result);
    }

    // 9. Custom converter
    [Fact]
    public void Pattern09_Converter()
    {
        var result = RunScenario("""
            using System;
            using System.Globalization;
            using FreakyKit.Forge;
            namespace S
            {
                public class Source { public DateTime Birthday { get; set; } }
                public class Dest   { public string Birthday { get; set; } = ""; }

                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDto(Source source);
                    [ForgeConverter]
                    public static string DateToString(DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                }

                public static class Scenario
                {
                    public static string Run() => MyForges.ToDto(new Source { Birthday = new DateTime(1815, 12, 10) }).Birthday;
                }
            }
            """);
        Assert.Equal("1815-12-10", result);
    }

    // 10. Expression projection — compile the expression and compare with the imperative method.
    // EF Core SQL translation is covered by tests/FreakyKit.Forge.EFCore.Tests.
    [Fact]
    public void Pattern10_ExpressionMatchesImperative()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Person    { public string Name { get; set; } = ""; public int Age { get; set; } }
                public class PersonDto { public string Name { get; set; } = ""; public int Age { get; set; } }

                [Forge]
                public static partial class PersonForges
                {
                    [ForgeMethod(GenerateExpression = true)]
                    public static partial PersonDto ToDto(Person source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var p = new Person { Name = "Lin", Age = 41 };
                        var viaExpr = PersonForges.ToDtoExpression.Compile()(p);
                        var viaMethod = PersonForges.ToDto(p);
                        return $"{viaExpr.Name}|{viaExpr.Age}|{viaMethod.Name == viaExpr.Name && viaMethod.Age == viaExpr.Age}";
                    }
                }
            }
            """);
        Assert.Equal("Lin|41|True", result);
    }

    // 11. Before/after hooks
    [Fact]
    public void Pattern11_Hooks_RunAroundMapping()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class AuditEntry { public string Action { get; set; } = ""; }
                public class AuditDto   { public string Action { get; set; } = ""; public string Note { get; set; } = ""; }

                [Forge]
                public static partial class AuditForges
                {
                    public static string Log = "";
                    public static partial AuditDto ToDto(AuditEntry source);

                    static partial void OnBeforeToDto(AuditEntry source);
                    static partial void OnAfterToDto(AuditEntry source, AuditDto result);

                    // The before hook changes the source; the after hook records what was mapped.
                    static partial void OnBeforeToDto(AuditEntry source) { Log += "before;"; source.Action = source.Action.ToUpperInvariant(); }
                    static partial void OnAfterToDto(AuditEntry source, AuditDto result) { Log += $"after:{result.Action};"; result.Note = "mapped"; }
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var dto = AuditForges.ToDto(new AuditEntry { Action = "login" });
                        return $"{dto.Action}|{dto.Note}|{AuditForges.Log}";
                    }
                }
            }
            """);
        // "LOGIN" in the DTO and in the after hook proves the before hook ran before the copy,
        // and the after hook ran after it.
        Assert.Equal("LOGIN|mapped|before;after:LOGIN;", result);
    }

    // 12. Cross-class nested forging with [ForgeUses]
    [Fact]
    public void Pattern12_ForgeUses_CrossClassNested()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Address    { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Company    { public string Name { get; set; } = ""; }
                public class CompanyDto { public string Name { get; set; } = ""; }
                public class Person    { public Address Home { get; set; } = new(); public Company Employer { get; set; } = new(); }
                public class PersonDto { public AddressDto Home { get; set; } = new(); public CompanyDto Employer { get; set; } = new(); }

                [Forge] public static partial class AddressForges { public static partial AddressDto ToAddressDto(Address source); }
                [Forge] public static partial class CompanyForges { public static partial CompanyDto ToCompanyDto(Company source); }

                [Forge]
                [ForgeUses(typeof(AddressForges), typeof(CompanyForges))]
                public static partial class PersonForges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial PersonDto ToDto(Person source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var dto = PersonForges.ToDto(new Person { Home = new Address { City = "Kyoto" }, Employer = new Company { Name = "Acme" } });
                        return $"{dto.Home.City}|{dto.Employer.Name}";
                    }
                }
            }
            """);
        Assert.Equal("Kyoto|Acme", result);
    }

    // 13. Strict mapping — a fully mapped strict method builds and runs; [ForgeIgnore] excludes a member
    [Fact]
    public void Pattern13_StrictMapping_AllMembersMapped()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Person    { public string Name { get; set; } = ""; public int Age { get; set; } [ForgeIgnore] public string InternalNotes { get; set; } = ""; }
                public class PersonDto { public string Name { get; set; } = ""; public int Age { get; set; } }

                [Forge]
                public static partial class StrictForges
                {
                    [ForgeMethod(StrictMapping = true)]
                    public static partial PersonDto ToDto(Person source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var dto = StrictForges.ToDto(new Person { Name = "Ada", Age = 36, InternalNotes = "x" });
                        return $"{dto.Name}|{dto.Age}";
                    }
                }
            }
            """);
        Assert.Equal("Ada|36", result);
    }

    // 13. Strict mapping — drift on either side fails the build (FKF110 / FKF111)
    [Fact]
    public void Pattern13_StrictMapping_DriftFailsBuild()
    {
        var ex = Assert.ThrowsAny<System.Exception>(() => RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Person    { public string Name { get; set; } = ""; public string Secret { get; set; } = ""; }
                public class PersonDto { public string Name { get; set; } = ""; public string Email { get; set; } = ""; }

                [Forge]
                public static partial class StrictForges
                {
                    [ForgeMethod(StrictMapping = true)]
                    public static partial PersonDto ToDto(Person source);
                }

                public static class Scenario
                {
                    public static string Run() => StrictForges.ToDto(new Person()).Name;
                }
            }
            """));
        Assert.Contains("did not build", ex.Message);
        Assert.Contains("FKF110", ex.Message);
        Assert.Contains("FKF111", ex.Message);
    }

    // 14. Conditional mapping
    [Fact]
    public void Pattern14_Condition()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Person { public decimal? Salary { get; set; } public bool IsManager { get; set; } }
                public class Dest
                {
                    [ForgeMap("Salary", Condition = nameof(PersonForges.CanUpdateSalary))]
                    public decimal? Salary { get; set; }
                }

                [Forge]
                public static partial class PersonForges
                {
                    [ForgeMethod]
                    public static partial Dest ToDto(Person source);
                    internal static bool CanUpdateSalary(Person source) => source.IsManager;
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var manager = PersonForges.ToDto(new Person { Salary = 100m, IsManager = true });
                        var other = PersonForges.ToDto(new Person { Salary = 100m, IsManager = false });
                        return $"{manager.Salary}|{other.Salary?.ToString() ?? "<null>"}";
                    }
                }
            }
            """);
        Assert.Equal("100|<null>", result);
    }

    // 15. Dictionary ↔ object
    [Fact]
    public void Pattern15_DictionaryRoundTrip()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            using System.Collections.Generic;
            using System.Linq;
            namespace S
            {
                public class AppSettings { public string Theme { get; set; } = ""; public int Retries { get; set; } public string? Optional { get; set; } }

                [Forge]
                public static partial class ConfigForges
                {
                    [ForgeMethod]
                    [ForgeDictionary(NullValue = NullValuePolicy.Skip)]
                    public static partial Dictionary<string, object> ToDict(AppSettings settings);

                    [ForgeMethod]
                    [ForgeDictionary(KeyCasing = KeyCasingPolicy.CamelCase, MissingKey = MissingKeyPolicy.UseDefault)]
                    public static partial AppSettings FromDict(Dictionary<string, object> dict);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var dict = ConfigForges.ToDict(new AppSettings { Theme = "dark", Retries = 3, Optional = null });
                        var keys = string.Join(",", dict.Keys.OrderBy(k => k));
                        var values = $"{dict["Theme"]}|{dict["Retries"]}:{dict["Retries"].GetType().Name}";
                        var back = ConfigForges.FromDict(new Dictionary<string, object> { ["theme"] = "light" });
                        return $"{keys}|{values}|{back.Theme}|{back.Retries}";
                    }
                }
            }
            """);
        Assert.Equal("Retries,Theme|dark|3:Int32|light|0", result);
    }

    // 16. Nullable with default value
    [Fact]
    public void Pattern16_NullableDefaultValue()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Source { [ForgeMap("Age", DefaultValue = 18)] public int? Age { get; set; } }
                public class Dest   { public int Age { get; set; } }

                [Forge]
                public static partial class Forges { public static partial Dest ToDto(Source source); }

                public static class Scenario
                {
                    public static string Run() => $"{Forges.ToDto(new Source { Age = null }).Age}|{Forges.ToDto(new Source { Age = 40 }).Age}";
                }
            }
            """);
        Assert.Equal("18|40", result);
    }

    // 17. Constructor mapping, including a renamed constructor parameter
    [Fact]
    public void Pattern17_ConstructorMapping()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Source { public string Name { get; set; } = ""; public int Age { get; set; } }
                public class Dest
                {
                    public string Name { get; }
                    public int Age { get; }
                    public Dest(string name, int age) { Name = name; Age = age; }
                }
                public class Renamed
                {
                    public string FullName { get; }
                    public Renamed([ForgeMap("Name")] string fullName) { FullName = fullName; }
                }

                [Forge]
                public static partial class ImmutableForges
                {
                    public static partial Dest ToDto(Source source);
                    public static partial Renamed ToRenamed(Source source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var src = new Source { Name = "Turing", Age = 41 };
                        var d = ImmutableForges.ToDto(src);
                        return $"{d.Name}|{d.Age}|{ImmutableForges.ToRenamed(src).FullName}";
                    }
                }
            }
            """);
        Assert.Equal("Turing|41|Turing", result);
    }

    // 18. Records and init-only properties
    [Fact]
    public void Pattern18_RecordAndInitOnly()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public record PersonRecord(string Name, int Age);
                public class InitDto { public string Name { get; init; } = ""; public int Age { get; init; } }
                public class Source { public string Name { get; set; } = ""; public int Age { get; set; } }

                [Forge]
                public static partial class RecordForges
                {
                    public static partial PersonRecord ToRecord(Source source);
                    public static partial InitDto ToInit(Source source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var src = new Source { Name = "Ida", Age = 29 };
                        var r = RecordForges.ToRecord(src);
                        var i = RecordForges.ToInit(src);
                        return $"{r.Name}|{r.Age}|{i.Name}|{i.Age}";
                    }
                }
            }
            """);
        Assert.Equal("Ida|29|Ida|29", result);
    }

    // 19. Explicit mode — only [ForgeMethod] methods are forged; an unmarked partial keeps its own body
    [Fact]
    public void Pattern19_ExplicitMode()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Person        { public string Name { get; set; } = ""; }
                public class PersonDto     { public string Name { get; set; } = ""; }
                public class PersonSummary { public string Name { get; set; } = ""; }

                [Forge(Mode = ForgeMode.Explicit)]
                public static partial class SelectiveForges
                {
                    [ForgeMethod]
                    public static partial PersonDto ToDto(Person source);

                    public static partial PersonSummary ToSummary(Person source);
                    public static partial PersonSummary ToSummary(Person source) => new() { Name = "summary:" + source.Name };
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var p = new Person { Name = "Ida" };
                        return $"{SelectiveForges.ToDto(p).Name}|{SelectiveForges.ToSummary(p).Name}";
                    }
                }
            }
            """);
        // A generated ToSummary would be a second implementation (CS0757) and the scenario would not build.
        Assert.Equal("Ida|summary:Ida", result);
    }

    // 20. Reference sharing vs deep copy of collections
    [Fact]
    public void Pattern20_ShareReference()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            using System.Collections.Generic;
            namespace S
            {
                public class Person    { public List<string> Tags { get; set; } = new(); public List<string> History { get; set; } = new(); }
                public class PersonDto
                {
                    public List<string> Tags { get; set; } = new();
                    [ForgeMap("History", ShareReference = ForgePolicy.False)]
                    public List<string> History { get; set; } = new();
                }

                [Forge]
                public static partial class HotPathForges
                {
                    [ForgeMethod(ShareReference = ForgePolicy.True)]
                    public static partial PersonDto ToDto(Person source);
                    public static partial PersonDto ToDtoCopy(Person source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var p = new Person { Tags = new() { "a" }, History = new() { "h" } };
                        var shared = HotPathForges.ToDto(p);
                        var copied = HotPathForges.ToDtoCopy(p);
                        return $"{ReferenceEquals(shared.Tags, p.Tags)}|{ReferenceEquals(shared.History, p.History)}|{ReferenceEquals(copied.Tags, p.Tags)}|{string.Join(",", copied.Tags)}";
                    }
                }
            }
            """);
        Assert.Equal("True|False|False|a", result);
    }

    // 21. Polymorphic dispatch
    [Fact]
    public void Pattern21_PolymorphicDispatch()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class Animal { public string Name { get; set; } = ""; }
                public class Dog : Animal { public string Breed { get; set; } = ""; }
                public class Cat : Animal { public bool Indoor { get; set; } }
                public class AnimalDto { public string Name { get; set; } = ""; }
                public class DogDto : AnimalDto { public string Breed { get; set; } = ""; }
                public class CatDto : AnimalDto { public bool Indoor { get; set; } }

                [Forge]
                public static partial class AnimalForges
                {
                    public static partial DogDto MapDog(Dog source);
                    public static partial CatDto MapCat(Cat source);

                    [ForgePolymorphic(typeof(Dog), nameof(MapDog))]
                    [ForgePolymorphic(typeof(Cat), nameof(MapCat))]
                    public static partial AnimalDto MapAny(Animal source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var dog = AnimalForges.MapAny(new Dog { Name = "Rex", Breed = "Collie" });
                        var cat = AnimalForges.MapAny(new Cat { Name = "Tom", Indoor = true });
                        string unknown;
                        try { AnimalForges.MapAny(new Animal { Name = "?" }); unknown = "no throw"; }
                        catch (System.InvalidOperationException) { unknown = "threw"; }
                        return $"{dog.GetType().Name}:{((DogDto)dog).Breed}|{cat.GetType().Name}:{((CatDto)cat).Indoor}|{unknown}";
                    }
                }
            }
            """);
        Assert.Equal("DogDto:Collie|CatDto:True|threw", result);
    }

    // 22. Mapping profiles with [ForgeIncludes]
    [Fact]
    public void Pattern22_ForgeIncludes()
    {
        var result = RunScenario("""
            using System;
            using FreakyKit.Forge;
            namespace S
            {
                // Audit/AuditCreatedBy go beyond the recipe: only the base profile flattens them, so
                // AuditCreatedBy is set only if the profile's assignments are actually merged. (Id and
                // CreatedAt would be copied by ordinary inherited-member matching anyway.)
                public class AuditInfo  { public string CreatedBy { get; set; } = ""; }
                public class BaseEntity { public int Id { get; set; } public DateTime CreatedAt { get; set; } public AuditInfo Audit { get; set; } = new(); }
                public class BaseDto    { public int Id { get; set; } public DateTime CreatedAt { get; set; } public string AuditCreatedBy { get; set; } = ""; }
                public class Person : BaseEntity { public string Name { get; set; } = ""; }
                public class PersonDto : BaseDto  { public string Name { get; set; } = ""; }

                [Forge]
                public static partial class BaseForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial BaseDto ToBaseDto(BaseEntity source);
                }

                [Forge]
                [ForgeIncludes(typeof(BaseForges))]
                public static partial class PersonForges { public static partial PersonDto ToDto(Person source); }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var created = new DateTime(2020, 1, 2);
                        var dto = PersonForges.ToDto(new Person { Id = 7, CreatedAt = created, Name = "Neo", Audit = new AuditInfo { CreatedBy = "ops" } });
                        return $"{dto.Id}|{dto.CreatedAt == created}|{dto.Name}|{dto.AuditCreatedBy}";
                    }
                }
            }
            """);
        Assert.Equal("7|True|Neo|ops", result);
    }

    // 23. Generic wrappers
    [Fact]
    public void Pattern23_GenericWrappers()
    {
        var result = RunScenario("""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using FreakyKit.Forge;
            namespace S
            {
                public class Person { public string Name { get; set; } = ""; }
                public class PersonDto { public string Name { get; set; } = ""; }
                public class Order { public int Id { get; set; } }
                public class OrderDto { public int Id { get; set; } }
                public class ApiResponse<T>
                {
                    public int Status { get; set; }
                    public T? Data { get; set; }
                    public List<T> Items { get; set; } = new();
                }
                public record Result<T>(bool Ok, T Value);

                [Forge] public static partial class PersonForges { public static partial PersonDto ToDto(Person source); }
                [Forge] public static partial class OrderForges { public static partial OrderDto ToDto(Order source); }

                [Forge]
                public static partial class Wrappers
                {
                    public static partial ApiResponse<TOut> ToResponse<TIn, TOut>(ApiResponse<TIn> source, Func<TIn, TOut> map);
                    public static partial Result<TOut> ToResult<TIn, TOut>(Result<TIn> source, Func<TIn, TOut> map);
                }

                public static partial class Wrappers
                {
                    public static partial void Apply<TIn, TOut>(ApiResponse<TIn> source, ApiResponse<TOut> dest, Func<TIn, TOut> map);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var personResponse = new ApiResponse<Person> { Status = 200, Data = new Person { Name = "Ann" }, Items = { new Person { Name = "Bo" } } };
                        var orderResponse = new ApiResponse<Order> { Status = 404 };
                        var personResult = new Result<Person>(true, new Person { Name = "Cy" });

                        ApiResponse<PersonDto> people = Wrappers.ToResponse(personResponse, PersonForges.ToDto);
                        ApiResponse<OrderDto> orders = orderResponse.ToResponse(OrderForges.ToDto);
                        ApiResponse<string> names = personResponse.ToResponse(p => p.Name);
                        Result<PersonDto> result = Wrappers.ToResult(personResult, PersonForges.ToDto);

                        var existingDtoResponse = new ApiResponse<PersonDto>();
                        personResponse.Apply(existingDtoResponse, PersonForges.ToDto);

                        return $"{people.Status}|{people.Data!.Name}|{people.Items[0].Name}|{orders.Status}|{orders.Data == null}|{names.Data}|{result.Ok}|{result.Value.Name}|{existingDtoResponse.Status}|{existingDtoResponse.Data!.Name}";
                    }
                }
            }
            """);
        Assert.Equal("200|Ann|Bo|404|True|Ann|True|Cy|200|Ann", result);
    }
}
