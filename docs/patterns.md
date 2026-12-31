# Common Patterns & Cookbook

Copy-paste recipes for the most frequent Forge use cases. Each pattern is self-contained — paste it into your project and adapt the type names.

Every recipe here is compiled, run, and checked against its expected output by `tests/FreakyKit.Forge.Integration.Tests/Runtime/PatternRuntimeTests.cs`. For recipe 10, that test compiles the expression and compares it with the imperative method; translation to SQL through EF Core is covered by `tests/FreakyKit.Forge.EFCore.Tests`. If you change a recipe, change its test too.

> **Migrating from another library?** See the dedicated migration guides: [AutoMapper](migrate-from-automapper.md) · [Mapperly](migrate-from-mapperly.md) · [Mapster](migrate-from-mapster.md) · [Facet](migrate-from-facet.md)

---

## 1. Basic Property Mapping

The simplest case: two types with matching property names.

```csharp
public class Person    { public string Name { get; set; } = ""; public int Age { get; set; } }
public class PersonDto { public string Name { get; set; } = ""; public int Age { get; set; } }

[Forge]
public static partial class PersonForges
{
    public static partial PersonDto ToDto(Person source);
}

// Usage:
var dto = PersonForges.ToDto(person);
var dto2 = person.ToDto(); // extension method (on by default)
```

---

## 2. Rename Properties with `[ForgeMap]`

When source and destination have different property names.

```csharp
public class Employee  { public string FullName { get; set; } = ""; }
public class EmployeeDto
{
    [ForgeMap("FullName")]
    public string DisplayName { get; set; } = "";
}

[Forge]
public static partial class EmployeeForges
{
    public static partial EmployeeDto ToDto(Employee source);
}
// Generates: __result.DisplayName = source.FullName;
```

---

## 3. Nested Object Mapping

Map a child object using a separate forge method.

```csharp
public class Address    { public string City { get; set; } = ""; public string Zip { get; set; } = ""; }
public class AddressDto { public string City { get; set; } = ""; public string Zip { get; set; } = ""; }

public class Customer    { public string Name { get; set; } = ""; public Address Home { get; set; } = new(); }
public class CustomerDto { public string Name { get; set; } = ""; public AddressDto Home { get; set; } = new(); }

[Forge]
public static partial class CustomerForges
{
    public static partial AddressDto ToAddressDto(Address source);

    [ForgeMethod(AllowNestedForging = true)]
    public static partial CustomerDto ToDto(Customer source);
}
// Generates: __result.Home = source.Home != null ? ToAddressDto(source.Home) : null;
```

---

## 4. Flatten Nested Properties

Map `source.Address.City` to `dest.AddressCity` without writing a nested forge method.

```csharp
public class Address { public string City { get; set; } = ""; public string Zip { get; set; } = ""; }
public class Source  { public Address Address { get; set; } = new(); }
public class FlatDto { public string AddressCity { get; set; } = ""; public string AddressZip { get; set; } = ""; }

[Forge]
public static partial class FlatForges
{
    [ForgeMethod(AllowFlattening = true)]
    public static partial FlatDto ToDto(Source source);
}
// Generates:
//   __result.AddressCity = source.Address?.City;
//   __result.AddressZip = source.Address?.Zip;
```

Flattening requires the nested property type to match the destination type exactly. A name match with a different type (e.g. `Address.Zip` is `int`, `AddressZip` is `string`) is left unmapped and reported as FKF544.

---

## 5. Update an Existing Object (Patch Pattern)

Modify an existing object in place — useful for PATCH APIs.

```csharp
public class UpdateRequest { public string? Name { get; set; } public string? Email { get; set; } }
public class User          { public string Name { get; set; } = ""; public string Email { get; set; } = ""; }

[Forge]
public static partial class UserForges
{
    [ForgeMethod(IgnoreIfNull = ForgePolicy.True)]
    public static partial void ApplyUpdate(UpdateRequest source, User existing);
}
// Generates:
//   if (source.Name != null) existing.Name = source.Name;
//   if (source.Email != null) existing.Email = source.Email;
```

---

## 6. Collection Mapping

Map a list of entities to a list of DTOs.

```csharp
[Forge]
public static partial class OrderForges
{
    public static partial OrderDto ToDto(Order source);

    // Collection projection — delegates to ToDto per element
    public static partial List<OrderDto>? ToDtos(List<Order>? source);
}
// Generates: return source != null ? source.Select(x => ToDto(x)).ToList() : null;
```

---

## 7. Enum Mapping (Cast vs ByName)

```csharp
public enum SourceStatus { Active, Inactive, Pending }
public enum DestStatus   { Active, Inactive, Pending }

public class Source { public SourceStatus Status { get; set; } }
public class Dest   { public DestStatus Status { get; set; } }

[Forge]
public static partial class StatusForges
{
    // Default (Cast) — fastest, works when underlying values match
    [ForgeMethod]
    public static partial Dest ToDto(Source source);
    // Generates: __result.Status = (DestStatus)source.Status;

    // ByName — safer when values might differ
    [ForgeMethod(MappingStrategy = ForgeMapping.ByName)]
    public static partial Dest ToDtoSafe(Source source);
    // Generates a switch expression mapping each member by name
}
```

---

## 8. Enum-String Conversion

```csharp
public class Order    { public OrderStatus Status { get; set; } }
public class OrderDto { public string Status { get; set; } = ""; }

[Forge]
public static partial class OrderForges
{
    public static partial OrderDto ToDto(Order source);
    // Generates: __result.Status = source.Status.ToString();

    public static partial Order FromDto(OrderDto source);
    // Generates: __result.Status = Enum.Parse<OrderStatus>(source.Status);
}
```

With a fallback for invalid strings:

```csharp
public class OrderDto
{
    [ForgeMap("Status", DefaultValue = OrderStatus.Unknown)]
    public OrderStatus Status { get; set; }
}
// Generates: Enum.TryParse<OrderStatus>(source.Status, out var __parsed) ? __parsed : OrderStatus.Unknown;
```

---

## 9. Custom Type Converter

Bridge types that have no automatic conversion.

```csharp
public class Source { public DateTime Birthday { get; set; } }
public class Dest   { public string Birthday { get; set; } = ""; }

[Forge]
public static partial class MyForges
{
    public static partial Dest ToDto(Source source);

    [ForgeConverter]
    public static string DateToString(DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
// Generates: __result.Birthday = DateToString(source.Birthday);
```

---

## 10. EF Core Projection Expression

Generate an expression tree for `IQueryable.Select()` — the mapping runs as SQL.

```csharp
[Forge]
public static partial class PersonForges
{
    [ForgeMethod(GenerateExpression = true)]
    public static partial PersonDto ToDto(Person source);
}

// Use in EF Core:
var dtos = await dbContext.People
    .Where(p => p.IsActive)
    .Select(PersonForges.ToDtoExpression)
    .ToListAsync();
```

Nested forge methods are inlined into the expression, so keep them in the same forge class — a nested method from a `[ForgeUses]` class can't be inlined, and that member is left out of the projection (FKF506). Members dropped inside an inlined nested method are reported with their full path, e.g. `Address.Zip`.

---

## 11. Before/After Hooks

Run custom logic before or after the generated mapping.

```csharp
[Forge]
public static partial class AuditForges
{
    public static partial AuditDto ToDto(AuditEntry source);

    // Declare the hooks (C# requires a declaration for every partial method)...
    static partial void OnBeforeToDto(AuditEntry source);
    static partial void OnAfterToDto(AuditEntry source, AuditDto result);

    // ...then implement them (here, or in another part of the same partial class)
    static partial void OnBeforeToDto(AuditEntry source)
    {
        // Validate or log before mapping
    }

    static partial void OnAfterToDto(AuditEntry source, AuditDto result)
    {
        result.MappedAt = DateTime.UtcNow;
    }
}
```

The same declare-then-implement pair works for a whole forge-shaped method you'd rather write yourself. Forge skips it (FKF022, Info), and generated methods can still call it as a nested forge method:

```csharp
[Forge]
public static partial class AuditForges
{
    [ForgeMethod(AllowNestedForging = true)]
    public static partial AuditDto ToDto(AuditEntry source);       // generated; calls ToUserDto for source.User

    public static partial UserDto ToUserDto(User source);          // FKF022 — implemented below, not generated
    public static partial UserDto ToUserDto(User source) => new() { Display = $"{source.First} {source.Last}" };
}
```

Don't put `[ForgeMethod]` on a method you implement (FKF020).

---

## 12. Cross-Class Method Sharing with `[ForgeUses]`

Reuse forge methods from other classes without duplicating them.

```csharp
[Forge]
public static partial class AddressForges
{
    public static partial AddressDto ToAddressDto(Address source);
}

[Forge]
public static partial class CompanyForges
{
    public static partial CompanyDto ToCompanyDto(Company source);
}

[Forge]
[ForgeUses(typeof(AddressForges), typeof(CompanyForges))]
public static partial class PersonForges
{
    [ForgeMethod(AllowNestedForging = true)]
    public static partial PersonDto ToDto(Person source);
    // Discovers ToAddressDto from AddressForges
    // Discovers ToCompanyDto from CompanyForges
}
```

Shared methods are called from `PersonForges`, so they must be `public` or `internal` — a `private` method on `AddressForges` isn't used (FKF200). Without `AllowNestedForging = true`, the members are skipped and FKF300 says which forge method was available.

---

## 13. Strict Mapping (Drift Detection)

Fail the build when source or destination types add new properties that aren't mapped.

```csharp
[Forge]
public static partial class StrictForges
{
    [ForgeMethod(StrictMapping = true)]
    public static partial PersonDto ToDto(Person source);
    // FKF110 error if Dest has unmapped members
    // FKF111 error if Source has unused members
    // FKF114 error if a Dest member matches by name but can't be assigned (get-only, private set)

    // Use [ForgeIgnore] to explicitly exclude intentionally unmapped members
}
```

---

## 14. Conditional Property Mapping

Only map a property when a condition is met.

```csharp
public class Person
{
    public decimal? Salary { get; set; }
    public bool IsManager { get; set; }
}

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
// Generates: if (CanUpdateSalary(source)) __result.Salary = source.Salary;
```

The condition's parameter may be a base class or interface of the source, so one method can guard several derived source types (`bool CanUpdateSalary(EmployeeBase source)`). `[ForgeMap]` options on a base DTO member apply to every derived DTO, and a condition declared on a `[ForgeIncludes]` profile class is found from the forge classes that include it.

---

## 15. Dictionary to/from Object

```csharp
[Forge]
public static partial class ConfigForges
{
    // Object to dictionary
    [ForgeMethod]
    [ForgeDictionary(NullValue = NullValuePolicy.Skip)]
    public static partial Dictionary<string, object> ToDict(AppSettings settings);

    // Dictionary to object with camelCase keys and defaults for missing
    [ForgeMethod]
    [ForgeDictionary(KeyCasing = KeyCasingPolicy.CamelCase, MissingKey = MissingKeyPolicy.UseDefault)]
    public static partial AppSettings FromDict(Dictionary<string, object> dict);
}
```

---

## 16. Nullable with Default Value

Safely map `int?` to `int` with a fallback.

```csharp
public class Source
{
    [ForgeMap("Age", DefaultValue = 0)]
    public int? Age { get; set; }
}

public class Dest { public int Age { get; set; } }
// Generates: __result.Age = source.Age ?? 0;
```

---

## 17. Constructor Mapping

Map to an immutable type via its constructor.

```csharp
public class Source { public string Name { get; set; } = ""; public int Age { get; set; } }
public class Dest
{
    public string Name { get; }
    public int Age { get; }
    public Dest(string name, int age) { Name = name; Age = age; }
}

[Forge]
public static partial class ImmutableForges
{
    public static partial Dest ToDto(Source source);
}
// Generates: var __result = new Dest(source.Name, source.Age);
```

With renamed constructor parameters:

```csharp
public class Dest
{
    public string FullName { get; }
    public Dest([ForgeMap("Name")] string fullName) { FullName = fullName; }
}
// Generates: var __result = new Dest(source.Name);
```

---

## 18. Init-Only / Record Types

```csharp
public record PersonRecord(string Name, int Age);

public class Source { public string Name { get; set; } = ""; public int Age { get; set; } }

[Forge]
public static partial class RecordForges
{
    public static partial PersonRecord ToRecord(Source source);
}
// Generates via constructor: var __result = new PersonRecord(source.Name, source.Age);
```

---

## 19. Explicit Mode (Opt-In Methods)

Only forge methods you explicitly mark.

```csharp
[Forge(Mode = ForgeMode.Explicit)]
public static partial class SelectiveForges
{
    [ForgeMethod]
    public static partial PersonDto ToDto(Person source);      // forged

    // Not marked: ignored by Forge (FKF002 warning), so you write its body yourself.
    // A public partial method without a body doesn't compile (CS8795).
    public static partial PersonSummary ToSummary(Person source);
    public static partial PersonSummary ToSummary(Person source) => new() { Name = source.Name };
}
```

---

## 20. Reference Sharing for Performance

Skip deep-copy on hot paths where you've measured the allocation cost.

```csharp
[Forge]
public static partial class HotPathForges
{
    // Method-level: share all collections
    [ForgeMethod(ShareReference = ForgePolicy.True)]
    public static partial PersonDto ToDto(Person source);

    // Per-member override: share most but deep-copy History
    // On Dest type:
    // [ForgeMap("History", ShareReference = ForgePolicy.False)]
    // public List<string> History { get; set; }
}
```

## 21. Polymorphic Mapping (Derived Type Dispatch)

Generate a switch expression that dispatches to the correct forge method based on runtime type. Useful for EF Core TPH inheritance.

```csharp
public class Animal { public string Name { get; set; } }
public class Dog : Animal { public string Breed { get; set; } }
public class Cat : Animal { public bool Indoor { get; set; } }

public class AnimalDto { public string Name { get; set; } }
public class DogDto : AnimalDto { public string Breed { get; set; } }
public class CatDto : AnimalDto { public bool Indoor { get; set; } }

[Forge]
public static partial class AnimalForges
{
    public static partial DogDto MapDog(Dog source);
    public static partial CatDto MapCat(Cat source);

    public static partial AnimalDto MapBase(Animal source);

    // Pure dispatch — no property mapping on this method
    [ForgePolymorphic(typeof(Dog), nameof(MapDog))]
    [ForgePolymorphic(typeof(Cat), nameof(MapCat))]
    public static partial AnimalDto MapAny(Animal source);

    // Optional base fallback — add as explicit arm
    // [ForgePolymorphic(typeof(Animal), nameof(MapBase))]
}
```

## 22. Mapping Profiles / Inheritance with `[ForgeIncludes]`

Reuse base-type mappings across forge classes without redeclaring them. When `DerivedSource : BaseSource` and `DerivedDto : BaseDto`, the base method's property assignments are inlined into the derived method.

```csharp
public class BaseEntity { public int Id { get; set; } public DateTime CreatedAt { get; set; } }
public class BaseDto { public int Id { get; set; } public DateTime CreatedAt { get; set; } }

public class Person : BaseEntity { public string Name { get; set; } }
public class PersonDto : BaseDto { public string Name { get; set; } }

[Forge]
public static partial class BaseForges
{
    public static partial BaseDto ToBaseDto(BaseEntity source);
}

[Forge]
[ForgeIncludes(typeof(BaseForges))]
public static partial class PersonForges
{
    public static partial PersonDto ToDto(Person source);
    // Inherits Id and CreatedAt mappings from BaseForges
    // Adds Name mapping locally
}
```

The included method must be generatable on its own. If it has errors (for example, `BaseDto` is abstract and has no viable constructor), nothing is inherited from it and the consuming method gets FKF543.

The included method keeps its own options: if it has `AllowFlattening = true` or `AllowNestedForging = true`, the members it maps that way are inherited even though the consuming method has neither — no FKF100/FKF101/FKF200/FKF300 for them.

Combine with `[ForgeUses]` for both inheritance and cross-class nested forging:

```csharp
public class Address { public string City { get; set; } }
public class AddressDto { public string City { get; set; } }

public class Person : BaseEntity { public string Name { get; set; } public Address Home { get; set; } }
public class PersonDto : BaseDto { public string Name { get; set; } public AddressDto Home { get; set; } }

[Forge]
public static partial class AddressForges
{
    public static partial AddressDto ToAddressDto(Address source);
}

[Forge]
[ForgeIncludes(typeof(BaseForges))]   // Inherit base assignments (Id, CreatedAt)
[ForgeUses(typeof(AddressForges))]     // Discover Address → AddressDto for nested forging
public static partial class PersonForges
{
    [ForgeMethod(AllowNestedForging = true)]
    public static partial PersonDto ToDto(Person source);
    // Id, CreatedAt inherited from BaseForges
    // Name mapped locally
    // Home mapped via AddressForges.ToAddressDto (nested forge)
}
```

---

## 23. Generic Wrappers (`ApiResponse<T>`, `Result<T>`, `PagedList<T>`)

One generic forge method maps a wrapper for every payload type. Pass the payload mapper as a `Func<TIn, TOut>`: a forge method group or a lambda.

```csharp
public class ApiResponse<T>
{
    public int Status { get; set; }
    public T? Data { get; set; }
    public List<T> Items { get; set; } = new();
}
public record Result<T>(bool Ok, T Value);

[Forge]
public static partial class Wrappers
{
    public static partial ApiResponse<TOut> ToResponse<TIn, TOut>(ApiResponse<TIn> source, Func<TIn, TOut> map);
    public static partial Result<TOut> ToResult<TIn, TOut>(Result<TIn> source, Func<TIn, TOut> map);
}

ApiResponse<PersonDto> people = Wrappers.ToResponse(personResponse, PersonForges.ToDto);
ApiResponse<OrderDto> orders = orderResponse.ToResponse(OrderForges.ToDto);    // extension forwarder
ApiResponse<string> names = personResponse.ToResponse(p => p.Name);
Result<PersonDto> result = Wrappers.ToResult(personResult, PersonForges.ToDto);  // record: through the constructor
```

`Status` is copied. `Data` is mapped with `map` (a null `Data` stays null and isn't passed to `map`). `Items` is mapped element by element. Generic methods can't generate an expression property (FKF545). A mapper that nothing calls gets FKF546. See [Generic Method](generator.md#generic-method).

Update an existing wrapper in place with a generic update method (source, destination, then the mappers):

```csharp
public static partial class Wrappers   // another part of the [Forge] class above: [Forge] goes on one part only
{
    public static partial void Apply<TIn, TOut>(ApiResponse<TIn> source, ApiResponse<TOut> dest, Func<TIn, TOut> map);
}

personResponse.Apply(existingDtoResponse, PersonForges.ToDto);
```

Share a generic base mapping through `[ForgeIncludes]`: the profile's type arguments are inferred from each consuming method, and its mapper calls use the consuming method's mapper with the same types (FKF547 when it has none):

```csharp
[Forge]
public static partial class PageProfiles
{
    [ForgeMethod(ShouldIncludeFields = true)]
    public static partial PageDto<TOut> ToPage<TIn, TOut>(Page<TIn> source, Func<TIn, TOut> map);
}

[Forge, ForgeIncludes(typeof(PageProfiles))]
public static partial class SearchForges
{
    // SearchPage<T> : Page<T>, SearchPageDto<T> : PageDto<T>: the Page fields are inherited and call 'convert'
    public static partial SearchPageDto<B> ToSearch<A, B>(SearchPage<A> page, Func<A, B> convert);
}
```
