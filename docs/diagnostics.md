# Diagnostics Reference

Forge emits 110 diagnostics across 9 categories. Error-severity diagnostics block source generation entirely for the affected forge class — no partial output is emitted.

**Quick terminology:** In diagnostic messages, **source** = the type you map FROM (the method parameter), **destination** = the type you map TO (the return type). A "source member" is a property on the input type; a "destination member" is a property on the output type.

## Mode & Visibility

### FKF001 — Explicit mode activated

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.Mode |
| **Message** | Forge class '{0}' uses explicit method selection mode. Only methods decorated with [ForgeMethod] will be treated as forge methods. |

Emitted on the forge class when `Mode = ForgeMode.Explicit` is set on `[Forge]`. Informational only — reminds you that unmarked methods will be ignored.

### FKF002 — Method ignored in explicit mode

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.Mode |
| **Message** | Method '{0}' in forge class '{1}' is ignored because explicit mode is active. Add [ForgeMethod] to include this method. |

Emitted when a method has the right shape to be a forge method but lacks the `[ForgeMethod]` attribute in a class using `ForgeMode.Explicit`. Add `[ForgeMethod]` to include the method, or remove it if it's intentionally excluded.

```csharp
[Forge(Mode = ForgeMode.Explicit)]
public static partial class MyForges
{
    [ForgeMethod]
    public static partial Dest ToDest(Source s);     // OK

    public static partial Other ToOther(Source s);   // FKF002
}
```

### FKF003 — Forge class not static

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Mode |
| **Message** | Forge class '{0}' is not static. Forge classes must be declared static. |

Emitted when a class has `[Forge]` but is not declared `static`. The generator produces `static` method implementations and requires a static containing class. Add the `static` modifier to the class.

```csharp
// Wrong — FKF003
[Forge]
public partial class MyForges { ... }

// Correct
[Forge]
public static partial class MyForges { ... }
```

### FKF004 — Forge class not partial

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Mode |
| **Message** | Forge class '{0}' is not partial. Forge classes must be declared partial so the generator can add the implementation. |

Emitted when a class has `[Forge]` but is not declared `partial`. The source generator adds a second partial class declaration containing the method bodies; without `partial`, the generated code cannot be merged. Add the `partial` modifier to the class.

```csharp
// Wrong — FKF004
[Forge]
public static class MyForges { ... }

// Correct
[Forge]
public static partial class MyForges { ... }
```

### FKF005 — Forge attribute on non-class type

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Mode |
| **Message** | [Forge] on '{0}' has no effect. Only static partial classes are supported as forge containers. |

Emitted when `[Forge]` is applied to a struct, interface, record struct, or other non-class type. The source generator only processes static partial classes.

```csharp
// Wrong — FKF005
[Forge]
public partial struct MyForges { }

// Correct
[Forge]
public static partial class MyForges { ... }
```

### FKF010 — Private forge method ignored

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.Mode |
| **Message** | Private method '{0}' in forge class '{1}' is ignored. Set ShouldIncludePrivate = true on [Forge] to include private methods. |

Emitted when a private method has the forge method shape but `ShouldIncludePrivate` is false (the default). Set `ShouldIncludePrivate = true` on `[Forge]` to opt in.

### FKF011 — Private visibility enabled

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.Mode |
| **Message** | Forge class '{0}' has ShouldIncludePrivate = true. Private forge methods will be included. |

Informational. Emitted on the class when `ShouldIncludePrivate = true`.

---

## Method Shape

### FKF020 — Forge method declares a body

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.MethodShape |
| **Message** | Forge method '{0}' must not have an implementation body. Remove the body; the generator will provide it. |

Forge methods must be declaration-only partial methods. The source generator provides the implementation. Remove the body.

```csharp
// Wrong — has a body
public static partial PersonDto ToDto(Person source)
{
    return new PersonDto(); // FKF020
}

// Correct — declaration only
public static partial PersonDto ToDto(Person source);
```

Also reported (on the body) when a `[ForgeMethod]` declaration has a separate hand-written implementation part: the attribute asks Forge to generate the method, the implementation says you wrote it. The generator doesn't add a second body, so there's no CS0757 — remove either the attribute or the implementation. Without `[ForgeMethod]`, a hand-written implementation is FKF022 (Info) instead.

```csharp
[ForgeMethod] public static partial PersonDto ToDto(Person source);
public static partial PersonDto ToDto(Person source) => new() { Name = source.Name };   // FKF020
```

### FKF022 — Forge-shaped method implemented by hand

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.MethodShape |
| **Message** | Method '{0}' has a hand-written implementation, so Forge does not generate it. Remove the implementation to have it generated. |

In implicit mode every static partial method with a forge shape is a forge method. One that already has an implementation part you wrote is left alone: it isn't generated (no CS0757 from a second body), gets no extension method forwarder, isn't inherited through `[ForgeIncludes]` and doesn't count as an overload of a generated method (FKF030). Generated methods can still call it as a nested forge method; an expression property can't inline it (FKF506).

Not reported for hooks (`void OnBefore*`/`OnAfter*`, which you always implement), nor in explicit mode, where only `[ForgeMethod]` methods are generated.

```csharp
[Forge]
public static partial class Mappers
{
    public static partial PersonDto ToDto(Person source);                  // generated

    public static partial AddressDto ToAddress(Address source);            // FKF022 — written by hand
    public static partial AddressDto ToAddress(Address source) => new() { City = source.City.Trim() };
}
```

### FKF021 — ForgeMethod has invalid shape

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.MethodShape |
| **Message** | Method '{0}' has [ForgeMethod] but {1}. No implementation will be generated. |

Emitted by the generator when a method is explicitly marked `[ForgeMethod]` but cannot be a forge method, so it is skipped. The message says why: the method is not static, not declared `partial`, or has the wrong parameters for its return type. Create methods take exactly one parameter and return a value; update methods take two parameters (source, destination) and return `void`. A [generic forge method](generator.md#generic-method) takes the source (and, for an update method returning `void`, the destination) followed only by `Func<TIn, TOut>` mapper parameters, at most one per type pair. A `partial` method with a body is reported as FKF020 instead.

```csharp
[Forge]
public static partial class MyForges
{
    [ForgeMethod]
    public static partial PersonDto ToDto(Person a, Person b);   // FKF021 — create needs one parameter

    [ForgeMethod]
    public static PersonDto ToDto2(Person source) => new();     // FKF021 — not partial

    [ForgeMethod]
    public static partial Box<T> ToBox<T>(Box<T> source, int count);   // FKF021 — generic method parameter that isn't a Func mapper
}
```

### FKF030 — Forge method name overloaded

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.MethodShape |
| **Message** | Forge method name '{0}' in class '{1}' is used more than once. Forge method names must be unique within a forge class. |

Two or more forge methods in the same class share the same name. Forge method names must be unique within a forge class. Rename one of the methods.

```csharp
[Forge]
public static partial class MyForges
{
    public static partial DtoA ToDest(SourceA source);  // FKF030
    public static partial DtoB ToDest(SourceB source);  // FKF030 — same name
}
```

### FKF040 — Update mode activated

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.MethodShape |
| **Message** | Forge method '{0}' uses update mode. The destination object will be modified in place. |

Emitted when a forge method uses the update mapping shape: `void` return type with two parameters (source + destination). The destination object's members will be overwritten in place, with no construction or return.

```csharp
public static partial void Update(Person source, PersonDto existing);
// Generates: existing.Name = source.Name;
```

### FKF041 — Update destination has no settable members

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.MethodShape |
| **Message** | Update forge method '{0}' destination type '{1}' has no settable members. |

The destination type of an update forge method has no settable properties or fields. There is nothing to update.

A member is considered **non-settable** if it is:

- A property with no setter (get-only)
- A property with an `init`-only setter (`{ get; init; }`)
- A `readonly` field
- A `const` field

If every matching destination member falls into one of these categories, FKF041 is emitted.

### FKF042 — Zero members mapped

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.MethodShape |
| **Message** | Forge method '{0}' produces no member assignments. Source type '{1}' and destination type '{2}' have no matchable members. |

Emitted when a forge method results in zero assignments — source and destination types share no matching member names. The generated method body will be effectively empty. This is almost always a mistake: check that the types are correct and that member names align (case-insensitive).

Not emitted for collection projection methods (where both parameter and return type are collections) since those produce a LINQ expression rather than member assignments.

### FKF043 — Flattening enabled but no members flattened

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.MethodShape |
| **Message** | Forge method '{0}' has AllowFlattening = true but no destination members were matched via flattening. |

Emitted when `AllowFlattening = true` is set on a `[ForgeMethod]` but no destination member was matched by decomposing a nested source property. This means the flattening option had no effect — either no destination member names follow the `NavigationPropertyNestedProperty` convention (e.g., `AddressCity` for `Address.City`), or `AllowFlattening` is unnecessary and can be removed.

```csharp
// FKF043: AllowFlattening is on but Dest has no AddressCity-style members
[ForgeMethod(AllowFlattening = true)]
public static partial Dest ToDest(Source source);

// Fix: either remove AllowFlattening or add a flattened member like AddressCity to Dest
```

### FKF050 — Before hook detected

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.MethodShape |
| **Message** | Before hook '{0}' detected for forge method '{1}'. |

A partial method named `OnBefore{MethodName}` was found in the forge class. It will be called before the mapping assignments.

```csharp
[Forge]
public static partial class MyForges
{
    public static partial PersonDto ToDto(Person source);
    static partial void OnBeforeToDto(Person source);  // FKF050
}
```

### FKF051 — After hook detected

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.MethodShape |
| **Message** | After hook '{0}' detected for forge method '{1}'. |

A partial method named `OnAfter{MethodName}` was found in the forge class. It will be called after the mapping assignments, before the return statement.

```csharp
[Forge]
public static partial class MyForges
{
    public static partial PersonDto ToDto(Person source);
    static partial void OnAfterToDto(Person source, PersonDto result);  // FKF051
}
```

### FKF545 — Unsupported generic forge method

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.MethodShape |
| **Message** | Generic forge method '{0}' {1} |

A [generic forge method](generator.md#generic-method) uses something generic methods can't do. Nothing is generated for the class. The message names the reason:

- `GenerateExpression = true` — an `Expression<Func<,>>` property can't be generic.
- `[ForgePolymorphic]` — polymorphic dispatch methods can't be generic.
- Dictionary ↔ object conversion (one side is a dictionary, the other isn't).

Declare a closed (non-generic) forge method for these cases.

```csharp
[ForgeMethod(GenerateExpression = true)]
public static partial ApiResponse<TOut> ToResponse<TIn, TOut>(ApiResponse<TIn> source, Func<TIn, TOut> map);  // FKF545
```

### FKF546 — Mapper parameter is not used

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.MethodShape |
| **Message** | Mapper parameter '{0}' of forge method '{1}' is never called: no member, collection element, dictionary value or constructor parameter maps '{2}' to '{3}' |

A generic forge method calls a mapper parameter wherever a source value's type is the mapper's input type and the matching destination value's type is its output type. When nothing matches, callers still have to pass the mapper but it does nothing. Remove it, or check that the members that should use it have the same name and the mapper's types. The method is still generated.

```csharp
public class Box<T> { public T? Value { get; set; } }

// FKF546: nothing in Box<TIn> → Box<TOut> maps int to string
public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map, Func<int, string> format);
```

---

## Member Discovery

### FKF400 — Field ignored

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.MemberDiscovery |
| **Message** | Field '{0}' on type '{1}' is ignored because ShouldIncludeFields is false. Set ShouldIncludeFields = true on [ForgeMethod] to include fields. |

A public field was found on the source or destination type but excluded from member discovery because `ShouldIncludeFields` is false (the default). Set `ShouldIncludeFields = true` on `[ForgeMethod]` to include fields.

### FKF401 — Fields enabled

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.MemberDiscovery |
| **Message** | Forge method '{0}' has ShouldIncludeFields = true. Fields will be included in member discovery. |

Informational. Emitted when `ShouldIncludeFields = true` is set on a `[ForgeMethod]` attribute.

---

## Member Matching

### FKF100 — Destination member missing source

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Destination member '{0}.{1}' has no matching member in source type '{2}'. It will be left at its default value. |

A property (or field) exists on the destination type but no member with a matching name was found on the source type. The member will be left at its default value. This is a warning, not an error — generation proceeds.

> **Note:** Read-only destination members (get-only properties, init-only properties, readonly fields, const fields) are excluded from this check because the generator never assigns them. No FKF100 is emitted for members that cannot be written to.
>
> Members set through the selected constructor, and members an included `[ForgeIncludes]` profile assigns (e.g. the profile flattens `Customer.Name` into `CustomerName`), count as mapped. The same applies to FKF110.

### FKF101 — Source member unused

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Source member '{0}.{1}' has no matching member in destination type '{2}' and will not be mapped. |

A member exists on the source type but the destination type has no corresponding member. The source member is simply not mapped. This is a warning, not an error.

Source members that something else reads aren't reported: a flattened path's first segment, a constructor parameter (including one renamed with `[ForgeMap]`), or an assignment inherited from a `[ForgeIncludes]` profile. The same applies to FKF111.

### FKF102 — Member ignored via [ForgeIgnore]

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Member '{0}' on type '{1}' is excluded from mapping via [ForgeIgnore]. |

The member is marked with `[ForgeIgnore]` and will not participate in forge mapping. No FKF100/FKF101 warnings are emitted for ignored members.

> **Note:** This diagnostic is declared and reserved but is not currently emitted by the analyzer or generator. Ignored members are silently excluded. The diagnostic ID is reserved for future verbose output.

```csharp
public class Source
{
    public string Name { get; set; }
    [ForgeIgnore] public string InternalId { get; set; }  // silently skipped
}
```

### FKF103 — Custom member mapping

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Member '{0}' on type '{1}' is mapped to counterpart '{2}' via [ForgeMap]. |

A `[ForgeMap]` attribute is applied to this member, mapping it to a differently-named member on the counterpart type.

> **Note:** This diagnostic is declared and reserved but is not currently emitted by the analyzer or generator. Custom mappings are applied silently. The diagnostic ID is reserved for future verbose output.

```csharp
public class Source { [ForgeMap("Name")] public string FirstName { get; set; } }
// Custom mapping applied silently
```

### FKF104 — ForgeMap target not found

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Member '{0}' on type '{1}' maps to '{2}' via [ForgeMap], but no member named '{2}' was found on the counterpart type. |

The `[ForgeMap]` attribute specifies a target member name that does not exist on the counterpart type. Check the target name for typos.

### FKF105 — Duplicate ForgeMap target

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Multiple members map to the same target key '{0}'. Member '{1}' on type '{2}' conflicts with a previous mapping. |

Two or more members on the same type map to the same counterpart member name. The later mapping overwrites the earlier one.

```csharp
public class Source
{
    [ForgeMap("Name")] public string First { get; set; }
    [ForgeMap("Name")] public string Last { get; set; }  // FKF105 — conflicts
}
```

### FKF106 — Flattened mapping applied

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Destination member '{0}' was mapped via flattening to source path '{1}.{2}'. |

The destination member was matched by flattening a nested source property. For example, `AddressCity` maps to `source.Address.City`.

> **Note:** This diagnostic is emitted by the **generator** only, not by the analyzer.

```csharp
[ForgeMethod(AllowFlattening = true)]
public static partial Dest ToDest(Source source);
// FKF106: AddressCity → Address.City
```

### FKF107 — Read-only destination member skipped

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Destination member '{0}.{1}' matches a source member but is read-only to the generated code and cannot be assigned. Add a public or internal setter, or exclude it with [ForgeIgnore]. |

Emitted when a destination member matches a source member by name but the generated code cannot write it: a get-only property, a readonly field, a setter that isn't accessible from the forge class (`private set`, `protected set`, or `internal set` from another assembly that doesn't grant `[InternalsVisibleTo]`), or an init-only property in an update method. Members inherited from a base class count too; when a derived class re-declares the member with `new`, the derived declaration decides. Either make the setter public or internal, supply the value through a constructor parameter, or exclude the member with `[ForgeIgnore]` to suppress this diagnostic. With `StrictMapping = true` it's reported as [FKF114](#fkf114--strict-read-only-destination-member) (Error) instead.

```csharp
public class PersonDto { public string Name { get; private set; } }  // FKF107 — setter is private
```

### FKF108 — Write-only source member skipped

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Source member '{0}.{1}' has no getter accessible to the generated code and cannot be read. It will not be mapped. |

Emitted when a source property has no getter, or its getter isn't accessible from the forge class (`private get`, `protected get`, or `internal get` from another assembly that doesn't grant `[InternalsVisibleTo]`). Since the generator reads from the source, such a member cannot participate in mapping and is excluded from member discovery.

### FKF109 — Member both ignored and explicitly mapped

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Member '{0}' on type '{1}' has both [ForgeIgnore] and [ForgeMap]. [ForgeIgnore] takes precedence — [ForgeMap] has no effect. |

A member has both `[ForgeIgnore]` and `[ForgeMap]` applied, which is a conflicting configuration. `[ForgeIgnore]` always wins — the member is excluded from mapping and the `[ForgeMap]` rename has no effect. Remove one of the attributes.

```csharp
// Wrong — conflicting attributes (FKF109)
[ForgeIgnore]
[ForgeMap("Name")]
public string FirstName { get; set; }

// Fix A: keep only [ForgeIgnore] to exclude the member
[ForgeIgnore]
public string FirstName { get; set; }

// Fix B: keep only [ForgeMap] to rename the member
[ForgeMap("Name")]
public string FirstName { get; set; }
```

---

## Strict Mapping (Drift Detection)

### FKF110 — Strict: destination member missing source

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Destination member '{0}.{1}' has no matching member in source type '{2}'. StrictMapping is enabled — all destination members must be mapped. |

Emitted instead of FKF100 when `StrictMapping = true` on the `[ForgeMethod]`. Every destination member must have a corresponding source member. This catches mapping drift when destination types gain new members that the source doesn't satisfy.

To fix:
- Add a matching member to the source type
- Exclude the destination member with `[ForgeIgnore]`
- Remove `StrictMapping = true` to downgrade to a warning

```csharp
[ForgeMethod(StrictMapping = true)]
public static partial Dest ToDest(Source source);
// FKF110 if Dest has a member not present in Source
```

### FKF111 — Strict: source member unused

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Source member '{0}.{1}' has no matching member in destination type '{2}'. StrictMapping is enabled — all source members must be consumed or explicitly ignored. |

Emitted instead of FKF101 when `StrictMapping = true` on the `[ForgeMethod]`. Every source member must have a corresponding destination member or be excluded with `[ForgeIgnore]`. This catches mapping drift when source types gain new members that aren't being mapped.

To fix:
- Add a matching member to the destination type
- Exclude the source member with `[ForgeIgnore]`
- Remove `StrictMapping = true` to downgrade to a warning

```csharp
[ForgeMethod(StrictMapping = true)]
public static partial Dest ToDest(Source source);
// FKF111 if Source has a member not present in Dest
```

### FKF114 — Strict: read-only destination member

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Destination member '{0}.{1}' matches a source member but is read-only to the generated code, so it is never mapped. StrictMapping is enabled — every name match must be mapped; add a public or internal setter, or exclude it with [ForgeIgnore]. |

Emitted instead of FKF107 when `StrictMapping = true` on the `[ForgeMethod]`. The destination member has a same-named source member, but the generated code can't write it (get-only, `private set`, readonly field, or init-only in an update method), so strict mode would otherwise pass with that member never mapped. Members set through the selected constructor aren't reported.

To fix:
- Add a public or internal setter (or an `init` accessor, for a create method)
- Set the member through a constructor parameter
- Exclude the destination member with `[ForgeIgnore]`
- Exclude the source member with `[ForgeIgnore]`, when nothing else reads it (the destination member then has no match)

```csharp
public class PersonDto { public string Name { get; private set; } = ""; }

[ForgeMethod(StrictMapping = true)]
public static partial PersonDto ToDto(Person source);   // FKF114 — Name matches but can't be assigned
```

### FKF112 — ForgeMap target is the member's own name

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Member '{0}' on type '{1}' has [ForgeMap("{2}")] which maps to its own name. [ForgeMap] has no effect — remove it. |

Emitted when a `[ForgeMap]` attribute specifies the same name as the member it's applied to. The rename is a no-op — the member would have been matched by name convention anyway. This is almost always a copy-paste mistake.

```csharp
// Wrong — FKF112: Name already maps to Name by convention
[ForgeMap("Name")]
public string Name { get; set; }

// Fix: remove [ForgeMap] or correct the target name
[ForgeMap("FullName")]
public string Name { get; set; }
```

### FKF113 — Member not accessible to generated code

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Member '{0}' on '{1}' is {2} and cannot be accessed by the generated code, so it is not mapped |

The generated mapping code lives in your static forge class, so it can only use public members and `internal` members from the same assembly or from an assembly that grants it `[InternalsVisibleTo]`. A private, protected, or private protected member — or an `internal` member from another assembly without `[InternalsVisibleTo]` — is skipped. FKF113 is emitted only when the other side has a member with the same name, so unrelated private members stay quiet. A destination member set through a constructor parameter is not reported.

The analyzer also reports the unmatched counterpart (FKF100/FKF101, or FKF110/FKF111 in strict mode); FKF113 explains why the match was skipped. An accessible member with an inaccessible accessor is reported separately — FKF108 for a getter, FKF107 for a setter.

```csharp
public class Person    { private string Name { get; set; } }   // FKF113 — member is private
public class PersonDto { public string Name { get; set; } }
```

### FKF530 — Ambiguous flattening

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Destination member '{0}' can be flattened from more than one source path (for example '{2}'). Ambiguous flattening is not allowed: add [ForgeIgnore] to the source property on the path you don't want, or rename a member so only one path matches. |

**Error — blocks source generation.** Emitted when a destination member name decomposes into more than one *complete* source path whose final property type matches the destination type. Partial matches that dead-end, or that end in a different type, don't count — so a name like `AddressCity` next to `Address.City` isn't ambiguous unless both paths actually resolve. Forge never silently picks one of two valid paths.

```csharp
public class Address     { public string CityName { get; set; } = ""; }
public class AddressCity { public string Name { get; set; } = ""; }

public class Source
{
    public Address Address { get; set; } = new();         // Address.CityName
    public AddressCity AddressCity { get; set; } = new(); // AddressCity.Name
}
public class Dest { public string AddressCityName { get; set; } = ""; }

[ForgeMethod(AllowFlattening = true)]
public static partial Dest ToDto(Source source);   // FKF530 — both paths resolve 'AddressCityName'
```

To fix, make exactly one path resolve:

```csharp
// Fix 1: ignore the source property on the path you don't want — flattening skips ignored properties
public class Source
{
    public Address Address { get; set; } = new();
    [ForgeIgnore(Side = ForgeIgnoreSide.Source)] public AddressCity AddressCity { get; set; } = new();
}
// Generates: __result.AddressCityName = source.Address?.CityName;

// Fix 2: rename a member so the names no longer overlap
public class Source
{
    public Address Address { get; set; } = new();
    public AddressCity PrimaryCity { get; set; } = new();
}

// Fix 3: take the member out of flattening and set it yourself in an after-hook
public class Dest { [ForgeIgnore] public string AddressCityName { get; set; } = ""; }
static partial void OnAfterToDto(Source source, Dest result);
static partial void OnAfterToDto(Source source, Dest result) => result.AddressCityName = source.Address.CityName;
```

`[ForgeMap]` takes a member name, not a path — `[ForgeMap("Address.CityName")]` reports FKF104.

### FKF531 — Deep flattening detected

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Destination member '{0}' uses deep flattening with {1} levels: {2}. Consider whether a simpler structure or nested forging would improve code clarity. |

Emitted when a destination member is matched via flattening that traverses 3 or more levels of nested properties. This is supported and works correctly, but may indicate overly-deep nesting that could be simplified.

```csharp
public class GeoPoint { public string Code { get; set; } }
public class Coordinates { public GeoPoint Point { get; set; } }
public class Address { public Coordinates Coords { get; set; } }
public class Source { public Address Address { get; set; } }
public class Dest { public string AddressCoordsPointCode { get; set; } }

[ForgeMethod(AllowFlattening = true)]
public static partial Dest ToDto(Source source);
// FKF531: 3 levels of flattening (Address.Coords.Point.Code)
```

No action required — this is informational only.

### FKF532 — Flattening nesting depth limit exceeded

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Destination member '{0}' exceeds the maximum flattening depth of 10 levels. Flattening stopped. |

Emitted when a destination member's flattened path would require traversing more than 10 levels of nested properties. Also emitted when a shallower path resolves but another candidate path passes the limit, because the mapping can't then be proven unambiguous. Flattening is limited to 10 levels to prevent unbounded recursive traversal and excessive generated code.

To fix:
- Restructure the source type hierarchy to be less deeply nested
- Use nested forging instead of flattening for this member (set `AllowNestedForging = true` and provide forge methods)
- Split the mapping into multiple steps with intermediate types

### FKF544 — Flattening path type mismatch

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Destination member '{0}' matches flattened source path '{1}' by name, but the types differ ('{2}' vs '{3}'). Flattening requires an exact type match, so the member is not mapped. |

Emitted when `AllowFlattening = true`, a destination member has no direct source match, and a nested source path matches it by name but has a different type. Flattening does not apply conversions, so the member is left unmapped. Make the types match, map the member in an after-hook, or rename one side.

```csharp
public class Address  { public int Zip { get; set; } }
public class Order    { public Address Address { get; set; } }
public class OrderDto { public string AddressZip { get; set; } }

[ForgeMethod(AllowFlattening = true)]
public static partial OrderDto ToDto(Order source);  // FKF544 — Address.Zip is int, AddressZip is string
```

---

## Type Safety

### FKF200 — Incompatible member types

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.TypeSafety |
| **Message** | Member '{0}': source type '{1}' is incompatible with destination type '{2}'. No forge conversion is available. |

A source and destination member share a name but have different types, and no forge method, converter, or automatic conversion exists to bridge them. This is an error — generation is blocked. A forge method or converter on a `[ForgeUses]` class that the consuming class can't call (e.g. `private`) doesn't count. When a nested forge method exists but `AllowNestedForging` is off — for the member, or for the elements / values of a collection or dictionary member — it's FKF300 instead. A member an included `[ForgeIncludes]` profile assigns isn't reported.

To fix:
- Provide a forge method that converts between the two types and set `AllowNestedForging = true`
- Add a `[ForgeConverter]` method that bridges the types
- Change one of the types to match
- Exclude the mismatched member with `[ForgeIgnore]`

```csharp
public class Source { public int Value { get; set; } }
public class Dest   { public string Value { get; set; } }  // int vs string — FKF200
```

### FKF201 — Nullable value type to non-nullable mapping

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.TypeSafety |
| **Message** | Member '{0}': mapping nullable value type '{1}' to non-nullable '{2}' will use .Value which may throw at runtime. |

A `Nullable<T>` value type is being mapped to its non-nullable counterpart `T` using `.Value`. This works but throws `InvalidOperationException` if the source value is null at runtime.

```csharp
public class Source { public int? Age { get; set; } }
public class Dest   { public int Age { get; set; } }
// Generates: __result.Age = source.Age.Value;  // FKF201
```

### FKF202 — Nullable mapping applied

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.TypeSafety |
| **Message** | Member '{0}': nullable mapping applied from '{1}' to '{2}'. |

The source and destination types differ only in nullability. The generator handles this automatically (direct assignment for `T` → `Nullable<T>`, `.Value` for `Nullable<T>` → `T`).

### FKF203 — Lossy implicit conversion

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.TypeSafety |
| **Message** | Member '{0}': implicit conversion from '{1}' to '{2}' may lose precision or data. |

A source and destination member differ in type, but an implicit conversion exists that may lose precision or data. Examples include:
- `float` → `double`: precision loss due to representation differences
- `int`/`uint` → `float`: 24-bit mantissa limits precision for large integers
- `long`/`ulong` → `float`/`double`: significant precision loss

The generator emits this warning to flag lossy conversions. If you're confident the loss is acceptable, you can suppress it or use an explicit `[ForgeConverter]` to document the intentional conversion. Safe implicit widening conversions (e.g., `byte` → `int`) do not emit this warning.

```csharp
public class Source { public float Value { get; set; } }
public class Dest   { public double Value { get; set; } }
// Generates: __result.Value = source.Value;  // FKF203: float → double may lose precision

public class Source2 { public int Count { get; set; } }
public class Dest2   { public float FloatCount { get; set; } }
// Generates: __result.FloatCount = source.Count;  // FKF203: int → float may lose precision
```

### FKF204 — Unsupported forge method type

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.TypeSafety |
| **Message** | Forge method '{0}' cannot be generated: {1} type '{2}' is not supported. Source and destination types must be classes, structs, records, collections (on both sides), or dictionaries. |

The generator maps between named types (classes, structs, records), between two collection types, or between an object and a dictionary. A method whose source or destination is any other kind of type — an array mapped to or from a non-collection type, a type parameter, a pointer, or `dynamic` — cannot be generated.

```csharp
public static partial PersonDto ToDto(int[] source);       // FKF204 — array → object
public static partial int[] ToArray(Person source);        // FKF204 — object → array
public static partial PersonDto[] ToDtos(Person[] source); // OK — collection on both sides
```

### FKF210 — Enum cast mapping

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.TypeSafety |
| **Message** | Member '{0}': enum cast from '{1}' to '{2}'. |

The source and destination members are different enum types. A direct cast (`(DestEnum)source.Value`) is generated. This is the default behavior.

### FKF211 — Enum name-based mapping

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.TypeSafety |
| **Message** | Member '{0}': enum name-based mapping from '{1}' to '{2}'. |

The source and destination members are different enum types. A switch expression mapping by member name is generated. Enabled with `MappingStrategy = ForgeMapping.ByName`.

### FKF212 — Enum member missing in destination

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.TypeSafety |
| **Message** | Enum member '{0}' in source type '{1}' has no corresponding member in destination type '{2}'. |

A member of the source enum type has no matching member (by name) in the destination enum type. The generated switch expression will throw for this value at runtime.

```csharp
public enum SourceStatus { Active, Inactive, Pending }
public enum DestStatus { Active, Inactive }  // FKF212: Pending is missing
```

### FKF230 — Enum ↔ string mapping applied

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.TypeSafety |
| **Message** | Member '{0}': enum ↔ string mapping from '{1}' to '{2}'. |

One member is an enum and the other is a string. The generator automatically converts between them:
- Enum → string: `source.Status.ToString()`
- String → enum: `Enum.Parse<StatusEnum>(source.Status)` (throws if invalid)
- With fallback: `Enum.TryParse<StatusEnum>(source.Status, out var result) ? result : fallback` (when `[ForgeMap]` provides a `DefaultValue`)

```csharp
public class Order { public Status Status { get; set; } }
public class OrderDto { public string Status { get; set; } }
// FKF230: Enum → string mapping applied (uses ToString())

public class Order { public string Status { get; set; } }
public class OrderDto
{
    [ForgeMap("Status", DefaultValue = Status.Unknown)]
    public Status Status { get; set; }
}
// FKF230: String → enum mapping applied (uses TryParse with fallback)
```

### FKF220 — Type converter used

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.TypeSafety |
| **Message** | Member '{0}': type converter '{1}' was used to convert from '{2}' to '{3}'. |

A method marked with `[ForgeConverter]` was used to bridge the type mismatch for this member.

```csharp
[ForgeConverter]
public static string ConvertDateTime(DateTime value) => value.ToString("yyyy-MM-dd");
// FKF220: Birthday converter used from DateTime to string
```

### FKF221 — Invalid converter signature

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.TypeSafety |
| **Message** | Method '{0}' is marked with [ForgeConverter] but has an invalid signature: {1}. The converter will be ignored. |

A method marked with `[ForgeConverter]` does not meet the requirements and will be silently ignored by the generator. This can cause an unexpected FKF200 error when users assume the converter is registered.

A valid converter must be: `static`, non-void, non-generic, and take exactly one parameter.

```csharp
// Wrong — two parameters (FKF221)
[ForgeConverter]
public static string ConvertDate(DateTime value, string format) => value.ToString(format);

// Wrong — void return (FKF221)
[ForgeConverter]
public static void ConvertDate(DateTime value) { }

// Correct
[ForgeConverter]
public static string ConvertDate(DateTime value) => value.ToString("yyyy-MM-dd");
```

### FKF222 — Duplicate converter for same type pair

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.TypeSafety |
| **Message** | Forge class '{0}' has multiple [ForgeConverter] methods that convert from '{1}' to '{2}'. Only one converter per type pair is allowed; duplicates will be ignored. |

Emitted when two or more valid `[ForgeConverter]` methods in the same forge class handle the same source-to-destination type pair. The generator picks one and ignores the rest. Remove the duplicates and keep only the converter you intend to use.

```csharp
// FKF222: both converters handle DateTime → string
[ForgeConverter]
public static string ConvertDate1(DateTime value) => value.ToString("yyyy-MM-dd");

[ForgeConverter]
public static string ConvertDate2(DateTime value) => value.ToString("dd/MM/yyyy");
```

---

## Nested / Collections

### FKF300 — Nested forging disabled

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Member '{0}': source type '{1}' differs from destination type '{2}'. A forge method exists for this conversion but AllowNestedForging is false. |

A member pair has different types and a forge method exists that could convert between them — on the current forge class or on a `[ForgeUses]` class — but `AllowNestedForging` is false on the current method. Set `AllowNestedForging = true` on `[ForgeMethod]` to enable it. Without it, the member is skipped.

The same applies to a collection or dictionary member whose elements / values only a nested forge method could map (`List<Order>` → `List<OrderDto>` with a `ToOrderDto` method): FKF300 and the member is skipped, not FKF200. A member an included `[ForgeIncludes]` profile assigns isn't reported.

```csharp
[Forge]
public static partial class MyForges
{
    public static partial AddressDto ToAddressDto(Address source);

    // FKF300 — forge method exists but AllowNestedForging is false
    public static partial PersonDto ToDto(Person source);

    // Fix: add [ForgeMethod(AllowNestedForging = true)]
    [ForgeMethod(AllowNestedForging = true)]
    public static partial PersonDto ToDtoFixed(Person source);  // OK
}
```

### FKF301 — Circular nested forge detected

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Circular nested forge detected: {0}. Circular references prevent code generation. Break the cycle by setting AllowNestedForging=false on one of the methods, or by not using nested forging for one of the member assignments. |

A cycle exists in the nested forge call graph—one forge method calls (directly or indirectly) another forge method that calls back to the first. Since nested forging resolves at compile time, cycles cannot be unwound and block generation for the entire forge class.

To fix it, break the cycle by disabling nested forging on one of the member assignments or on one of the methods:

```csharp
// Wrong — circular cycle: ToPersonDto → ToAddressDto → ToPersonDto
[Forge]
public static partial class MyForges
{
    [ForgeMethod(AllowNestedForging = true)]
    public static partial PersonDto ToPersonDto(Person source);  // calls ToAddressDto

    [ForgeMethod(AllowNestedForging = true)]
    public static partial AddressDto ToAddressDto(Address source);  // calls ToPersonDto → FKF301
}

// Fix: Disable nested forging on one method
[ForgeMethod(AllowNestedForging = false)]
public static partial AddressDto ToAddressDto(Address source);
```

### FKF310 — Collection mapping applied

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Member '{0}': collection mapping from '{1}' to '{2}'. |

The source and destination members are both collection types. The generator maps element-by-element using LINQ (`.ToList()`, `.ToArray()`, or `.Select(x => ...).ToList()` for different element types).

### FKF311 — Same-type collection reference-shared

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Member '{0}' is reference-shared with the source collection because ShareReference is true. Mutations to the destination will affect the source. |

When `ShareReference = true` is set (method-level via `[ForgeMethod]` or per-member via `[ForgeMap]`), Forge emits direct reference assignment for same-type mutable collections rather than the deep-copy default. This diagnostic fires per affected member as an audit trail: the source and destination will share the same collection instance, so mutations leak across.

```csharp
[ForgeMethod(ShareReference = true)]
public static partial PersonDto ToDto(Person source);
// __result.Tags = source.Tags;    ← reference share, FKF311 fires for Tags
```

If you didn't intend reference sharing, drop the `ShareReference = true` flag and Forge will deep-copy by default. See [Reference semantics for same-type collections](attributes.md#reference-semantics-for-same-type-collections) for the full reference.

### FKF312 — Same-type reference member shared

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Member '{0}' is the same type '{1}' on both source and destination and is shared by reference. Mutations to the destination will affect the source. Use a distinct DTO type with AllowNestedForging + a forge method to deep-copy. |

When a same-type **custom class** member appears on both source and destination (e.g. `Address Home { get; set; }` on both sides), Forge cannot auto-clone the value — it only generates property-by-property mapping for explicit forge methods. The destination receives the same instance the source had. Mutations leak across.

This diagnostic always fires for affected members; it cannot be silenced via `ShareReference` (which only affects collections). To get a deep copy, change the destination property to a distinct DTO type and use `AllowNestedForging` with a forge method:

```csharp
// Wrong — shared reference, FKF312:
public class Source { public Address Home { get; set; } }
public class Dest   { public Address Home { get; set; } }   // same type → ref share

// Right — distinct DTO type + forge method:
public class Source { public Address Home { get; set; } }
public class Dest   { public AddressDto Home { get; set; } }

[Forge]
public static partial class MyForges
{
    public static partial AddressDto ToAddressDto(Address source);

    [ForgeMethod(AllowNestedForging = true)]
    public static partial Dest ToDest(Source source);
}
```

### FKF313 — Conflicting ShareReference between source and destination

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Member '{0}': source-side [ForgeMap] sets ShareReference={1} but destination-side sets ShareReference={2}. The destination-side value ({2}) is used. |

Both the source-side and destination-side `[ForgeMap]` explicitly set `ShareReference` with different values. The destination-side wins (it bears the consequences of the mapping decision), but the warning surfaces the conflict so you can resolve it.

```csharp
public class Source
{
    [ForgeMap("Tags", ShareReference = true)]    // entity says "share is fine"
    public List<string> Tags { get; set; }
}

public class Dest
{
    [ForgeMap("Tags", ShareReference = false)]   // DTO says "I want my own copy" — wins
    public List<string> Tags { get; set; }
}
// FKF313 fires. Forge generates the deep-copy form.
```

To silence the warning, remove one of the conflicting attributes.

### FKF314 — NullFallback has no effect on value type

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Member '{0}': NullFallback has no effect because the source member is a value type and cannot be null. |

`NullFallback` is set on a destination member whose source counterpart is a value type. Value types cannot be null, so the fallback strategy is never invoked. Remove the `NullFallback` attribute to silence this warning.

```csharp
public struct Address { public string City { get; set; } }
public class Dest
{
    [ForgeMap("Home", NullFallback = NullFallback.DefaultConstruct)]  // FKF314
    public AddressDto Home { get; set; }
}
```

### FKF315 — IgnoreIfNull and NullFallback cannot both be set

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Member '{0}': Both IgnoreIfNull and NullFallback are set. These attributes are mutually exclusive — choose one strategy for handling null values. |

Both `IgnoreIfNull` and `NullFallback` are set on the same member. These attributes represent different strategies for handling null values and cannot be combined:

- **`IgnoreIfNull = true`** — skip the assignment if the source is null (preserve existing value)
- **`NullFallback = DefaultConstruct`** — construct a default instance if the source is null

Choose one:

```csharp
// Wrong — FKF315
[ForgeMap("Home", IgnoreIfNull = true, NullFallback = NullFallback.DefaultConstruct)]
public AddressDto Home { get; set; }

// Correct — pick one strategy
[ForgeMap("Home", IgnoreIfNull = true)]
public AddressDto Home { get; set; }

// OR

[ForgeMap("Home", NullFallback = NullFallback.DefaultConstruct)]
public AddressDto Home { get; set; }
```

---

### FKF316 — Conditional guard has no effect on init-only member

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Member '{0}': '{1}' has no effect because the member is init-only (or required) — it can only be set inside the object initializer, which cannot express a runtime guard. |

`IgnoreIfNull`, `IgnoreIfDefault`, and `Condition` all require a runtime `if` around the assignment. Init-only (`init;`) and `required` destination members can only be set inside the constructor's object initializer — there's no way to conditionally skip one there. Generation is blocked for that method until the conflict is resolved.

**Fix:** remove the guard attribute, or make the member settable outside the initializer (drop `init` in favor of a regular setter).

```csharp
// Wrong — FKF316: Id is init-only, IgnoreIfDefault has nowhere to apply
public class Dest
{
    [ForgeMap("Id", IgnoreIfDefault = true)]
    public int Id { get; init; }
}

// Correct — drop the guard
public class Dest
{
    public int Id { get; init; }
}

// OR — keep the guard, make the member settable
public class Dest
{
    [ForgeMap("Id", IgnoreIfDefault = true)]
    public int Id { get; set; }
}
```

---

## Construction

### FKF500 — Constructor ambiguity

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Construction |
| **Message** | Type '{0}' has multiple constructors that are equally viable for forge construction. |

The destination type has multiple accessible constructors where all parameters can be satisfied from source members. The generator cannot choose between them. Add a parameterless constructor or reduce to a single viable constructor.

### FKF501 — Missing constructor parameter

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Construction |
| **Message** | Constructor parameter '{0}' on type '{1}' has no matching source member in '{2}'. |

A required constructor parameter on the destination type has no matching source member (by name and type, case-insensitive). The constructor cannot be satisfied.

### FKF502 — No viable constructor

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Construction |
| **Message** | Type '{0}' has no viable constructor for forge construction. Provide a parameterless constructor or a constructor whose parameters can all be satisfied from source type '{1}'. |

No constructor on the destination type can be used. Either none is accessible to generated code (`public`, or `internal` in the forge assembly or one that grants it `[InternalsVisibleTo]`), or every accessible constructor has parameters that can't be matched from the source type.

### FKF503 — Destination type not instantiable

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Construction |
| **Message** | Destination type '{0}' cannot be constructed because it is {1}. Map to a concrete type instead. |

Emitted when the destination type cannot be instantiated with `new`: abstract classes, interfaces, and static classes all trigger this error. Use a concrete, non-static class as the mapping destination.

```csharp
// Wrong — FKF503: abstract class cannot be constructed
public abstract class Dest { ... }
public static partial Dest ToDest(Source source);

// Wrong — FKF503: interface cannot be constructed
public static partial IDest ToDest(Source source);

// Wrong — FKF503: static class cannot be constructed
public static class Dest { ... }
public static partial Dest ToDest(Source source);

// Correct
public class ConcreteDest : IDest { ... }
public static partial ConcreteDest ToDest(Source source);
```

> **Note on array type accessibility:** When a constructor parameter is an array type (e.g., `int[]`, `string[]`), the array's accessibility is validated by examining the element type's accessibility. Array element types in accessible constructors are validated using FKF501 if they are not publicly accessible and come from a different assembly.

### FKF504 — Expression generation incompatible with update method

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.MethodShape |
| **Message** | Forge method '{0}' has GenerateExpression = true but is an update method (void return, two parameters). Expressions can only be generated for create methods. |

`Expression<Func<TSource, TDest>>` models a pure function from source to destination. Update methods
modify state in place and have no return value, so no expression can be generated. Drop the flag,
or split the update method into a create method.

```csharp
// Wrong
[ForgeMethod(GenerateExpression = true)]
public static partial void Update(Source source, Dest existing);  // FKF504

// Correct: drop the flag, or convert to a create method
[ForgeMethod(GenerateExpression = true)]
public static partial Dest ToDest(Source source);
```

See [projections.md](projections.md) for the full projection-expression reference.

### FKF505 — Hooks ignored in generated expression

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.MethodShape |
| **Message** | Forge method '{0}' has GenerateExpression = true but defines a before/after hook; the hook will be invoked from the imperative method but not from the generated expression property |

Expression trees can't invoke arbitrary side-effectful methods. Before/after hooks remain wired
into the imperative partial method body but are omitted from the generated expression property.
If the hook performs state changes you need at query time, those changes won't happen when the
expression is used in `IQueryable.Select`.

### FKF506 — Member excluded from generated expression

| | |
|--|--|
| **Severity** | Info |
| **Category** | FreakyKit.Forge.TypeSafety |
| **Message** | Member '{0}' was excluded from the generated expression property: {1}. The imperative method still maps this member normally. |

Some mapping cases have no equivalent encoding inside an expression tree:

- **Custom converter** — user-defined static methods aren't translatable to SQL.
- **`IgnoreIfNull`** — conditional skipping doesn't exist in expression trees; every binding evaluates.
- **`IgnoreIfDefault`** — same issue as `IgnoreIfNull`: the guard is a runtime `if`, not expressible in an expression tree.
- **`Condition`** — a `[ForgeMap(Condition = ...)]` guard (including one resolved from a `[ForgeUses]`-included class) has no expression-tree form.
- **Non-translatable collection materializer** — EF translates only `.ToList()` and `.ToArray()`. Destinations like `HashSet<T>`, `ImmutableArray<T>`, `ImmutableList<T>`, `ImmutableHashSet<T>`, `ReadOnlyCollection<T>` are excluded.

The imperative method continues to map the member normally. The expression property emits with the
remaining translatable members.

**Nested forge methods.** When a nested forge method is inlined into the expression, the same rules apply to *its* members. Each member dropped from the inlined object initializer gets its own FKF506 with the full member path (for example `Address.Zip`). A nested forge method declared in another forge class (via `[ForgeUses]`) cannot be inlined at all — the whole member is excluded and the message says so.

### FKF507 — Circular nested forge in expression property

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Expression property for '{0}' cannot be generated because the nested forge call chain contains a cycle: {1}. Inlining would produce infinite source. |

Expression properties inline nested forge methods because EF cannot translate `Expression.Invoke`.
When two forge methods (or a chain) mutually reference each other via `AllowNestedForging = true`,
the inliner would recurse forever. Break the cycle by removing one direction, by using a converter,
or by dropping `GenerateExpression` on the involved methods.

```csharp
// Wrong: Address.Parent loops back to ToAddressDto
public class Address { public Address Parent { get; set; } }
[ForgeMethod(GenerateExpression = true, AllowNestedForging = true)]
public static partial AddressDto ToAddressDto(Address source);  // FKF507
```

### FKF508 — Deep nested-forge inlining in expression property

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Expression property for '{0}' inlines nested forge methods {1} levels deep. The generated source size grows multiplicatively; consider whether flattening or a converter would be cleaner. |

Each level of nested-forge inlining substitutes the full body of the nested expression into the
outer one. Deep chains produce large generated source files. This diagnostic fires when depth
exceeds four to surface the cost. No action is required — the expression still emits and runs
correctly. Consider flattening with `AllowFlattening = true` for shallow-but-wide member access if
the generated source is becoming unwieldy.

---

### FKF509 — Expression nesting depth limit exceeded

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Expression property for '{0}' exceeds the maximum nesting depth of 7 levels. This generates excessive source code and may cause compiler errors. Consider using flattening or a converter instead of nested-forge inlining. |

Expression property nesting depth is capped at 7 levels to prevent generating excessively large source files that could exceed compiler limits or cause performance issues. If your mapping requires deeper nesting, refactor to use flattening (`AllowFlattening = true`) or a custom converter instead.

### FKF514 — Expression property not generated

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.TypeSafety |
| **Message** | Forge method '{0}' has GenerateExpression = true, but no expression property is generated: {1} |

Emitted when `GenerateExpression = true` is set but the `<MethodName>Expression` property does not exist in the generated code, so any code that references it will not compile. The reason is one of:

- **Collection projection method** (`List<PersonDto> ToDtos(List<Person>)`) — expression properties are only generated for single-object create methods. Put `GenerateExpression = true` on the element method and use `.Select(Forges.ToDtoExpression)` on the query.
- **Dictionary mapping method** — dictionary ↔ object mapping has no expression-tree form.
- **Every member excluded** — each member was excluded for a reason reported by FKF506 (guards, converters, and so on), and construction is parameterless, so the projection would be an empty `new Dest()`. It is suppressed rather than silently projecting nothing.

Update methods (FKF504) and polymorphic dispatch methods (FKF805) have their own errors.

---

## Conditional/Predicate Mapping Diagnostics (FKF510–FKF513)

### FKF510 — Condition method not found

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Member '{0}': condition method '{1}' not found. Verify the method name and that it exists in the forge class. |

The `Condition` property on `[ForgeMap]` references a static method that doesn't exist on the forge class, its `[ForgeUses]` classes, or its `[ForgeIncludes]` profile classes. The method must be defined before it can be used for conditional assignment.

**Fix:** Add the missing method or correct the method name reference.

```csharp
// Wrong — FKF510: method not found
[ForgeMap("Age", Condition = nameof(ValidateAge))]
public int Age { get; set; }

// Correct
[ForgeMap("Age", Condition = nameof(IsValidAge))]
public int Age { get; set; }

internal static bool IsValidAge(Source source) => source.Age >= 0;
```

### FKF511 — Condition method has invalid signature

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Member '{0}': condition method '{1}' has invalid signature. Method must be static, accept exactly one parameter of the source type, and return bool. |

The condition method exists but has the wrong signature. Condition methods must be:
- Static
- Accept exactly one parameter: the source type, or a base class or interface of it
- Return `bool`

**Fix:** Update the method signature to match requirements.

```csharp
// Wrong — no parameters
private static bool IsValid() => true;  // FKF511

// Wrong — wrong parameter type (unrelated, or more derived than the source)
private static bool IsValid(OtherClass source) => true;  // FKF511

// Correct
private static bool IsValid(Source source) => true;

// Also correct — Source derives from EntityBase
private static bool IsValid(EntityBase source) => true;
```

### FKF512 — Condition method not accessible

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Member '{0}': condition method '{1}' is not accessible. Methods must be public or internal. |

The condition method exists and has the correct signature, but it's not accessible (private). The generated code needs to call this method, so it must be `public` or `internal`.

**Fix:** Change the access level.

```csharp
// Wrong — FKF512: private method
[ForgeMap("Name", Condition = nameof(ShouldMap))]
public string Name { get; set; }

private static bool ShouldMap(Source source) => !string.IsNullOrEmpty(source.Name);

// Correct
internal static bool ShouldMap(Source source) => !string.IsNullOrEmpty(source.Name);
```

---

### FKF513 — Condition method shadowed by included class

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | Member '{0}': condition method '{1}' exists in multiple included forge classes. Using '{2}' (first match); '{3}' is shadowed. |

Condition method resolution searches the current forge class first, then falls back to classes listed in `[ForgeUses]`, in declaration order, then to `[ForgeIncludes]` profile classes. If more than one included class declares a static method with the condition's name, the first one (in that order) is used and the rest are shadowed.

**Note:** This is a warning, not an error. It's intentional if you want a fallback, but it's worth knowing about to avoid calling the wrong method by accident.

**Fix (optional):** Reorder classes in `[ForgeUses]` if a different priority is preferred, or rename one of the methods to avoid the collision.

```csharp
// Generates FKF513 warning
[Forge]
public static partial class ConditionHelpersA
{
    public static bool IsPositive(Source source) => source.Value > 0;
}

[Forge]
public static partial class ConditionHelpersB
{
    public static bool IsPositive(Source source) => source.Value >= 0;
}

[Forge]
[ForgeUses(typeof(ConditionHelpersA), typeof(ConditionHelpersB))]
public static partial class MyForges
{
    [ForgeMethod]
    public static partial Dest ToDto(Source source);
}
// Both included classes declare IsPositive. ConditionHelpersA's method is used; ConditionHelpersB's is shadowed.
```

---

## Cross-Class Nested Forge Diagnostics (FKF520–FKF523)

### FKF520 — Included forge class not found

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Included forge class '{0}' not found. Verify the type name and assembly. |

The `[ForgeUses]` attribute references a type that doesn't exist or cannot be resolved.

**Fix:** Verify the type name is correct and the assembly is referenced.

### FKF521 — Included class not decorated with [Forge]

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Included class '{0}' is not decorated with [Forge]. Only forge classes can be included. |

All classes referenced in `[ForgeUses]` must be decorated with the `[Forge]` attribute.

**Fix:** Add `[Forge]` to the included class.

```csharp
// Wrong — FKF521: not a forge class
[ForgeUses(typeof(AddressHelpers))]
[Forge]
public static partial class PersonForges { ... }

public static partial class AddressHelpers { ... }  // Missing [Forge]

// Correct
[Forge]
public static partial class AddressHelpers { ... }
```

### FKF522 — Circular forge class includes

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Circular includes detected: {0}. Each forge class can only be included once in the chain. |

`[ForgeUses]` creates a circular dependency (e.g., A includes B, B includes A) or self-includes (A includes A).

**Fix:** Remove the circular reference or self-include.

```csharp
// Wrong — FKF522: self-include
[ForgeUses(typeof(PersonForges))]
[Forge]
public static partial class PersonForges { ... }

// Correct: include only other classes
[ForgeUses(typeof(AddressForges))]
[Forge]
public static partial class PersonForges { ... }
```

### FKF523 — Nested forge method shadowed

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Member '{0}': Method '{1}' exists in multiple included forge classes. Using '{2}' (first match); '{3}' is shadowed. |

Multiple classes in `[ForgeUses]` have methods for the same type mapping. The first included class's method is used; others are shadowed.

**Note:** This is a warning, not an error. It's intentional if you want a fallback, but it's worth knowing about to avoid surprises.

**Fix (optional):** Reorder classes in `[ForgeUses]` if a different priority is preferred, or consolidate duplicate methods.

```csharp
// Generates FKF523 warning
[ForgeUses(typeof(AddressForges1), typeof(AddressForges2))]
public static partial class PersonForges
{
    [ForgeMethod(AllowNestedForging = true)]
    public static partial PersonDto ToPersonDto(Person source);
}
// Both AddressForges1 and AddressForges2 have Address → AddressDto methods.
// AddressForges1's method is used; AddressForges2's is shadowed.
```

---

## Orphaned Attribute Validation Diagnostics (FKF524–FKF528)

### FKF524 — [ForgeUses] without [Forge] attribute

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Class '{0}' has [ForgeUses] attribute but is missing the [Forge] attribute. Add [Forge] to enable forge functionality. |

The `[ForgeUses]` attribute requires the containing class to also be decorated with `[Forge]`. `[ForgeUses]` by itself has no effect.

**Fix:** Add the `[Forge]` attribute to the class.

```csharp
// Wrong — FKF524: [ForgeUses] without [Forge]
[ForgeUses(typeof(AddressForges))]
public static partial class PersonForges { }

// Correct
[Forge]
[ForgeUses(typeof(AddressForges))]
public static partial class PersonForges { }
```

### FKF525 — [ForgeMethod] without [Forge] class

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Method '{0}' has [ForgeMethod] but is not in a [Forge] class. Add [Forge] to the containing class to enable forge functionality. |

The `[ForgeMethod]` attribute only works inside a class decorated with `[Forge]`. If you place it on a method in a non-forge class, the method is ignored.

**Fix:** Add the `[Forge]` attribute to the containing class.

```csharp
// Wrong — FKF525: [ForgeMethod] without [Forge] class
public static partial class PersonForges
{
    [ForgeMethod]
    public static partial PersonDto ToPersonDto(Person source);
}

// Correct
[Forge]
public static partial class PersonForges
{
    [ForgeMethod]
    public static partial PersonDto ToPersonDto(Person source);
}
```

### FKF526 — [ForgeConverter] without [Forge] class

| | |
|--|--|
| **Severity** | Error |
| **Category** | FreakyKit.Forge.Nested |
| **Message** | Method '{0}' has [ForgeConverter] but is not in a [Forge] class. Add [Forge] to the containing class to enable forge functionality. |

The `[ForgeConverter]` attribute only works inside a class decorated with `[Forge]`. If you place it on a method in a non-forge class, the method is not registered as a converter.

**Fix:** Add the `[Forge]` attribute to the containing class, or move the method to a forge class.

```csharp
// Wrong — FKF526: [ForgeConverter] without [Forge] class
public static class Converters
{
    [ForgeConverter]
    public static string ConvertAge(int age) => age.ToString();
}

// Correct
[Forge]
public static partial class MyForges
{
    [ForgeConverter]
    public static string ConvertAge(int age) => age.ToString();
}
```

### FKF527 — [ForgeMap] has no effect

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | [ForgeMap] on '{0}' has no effect: {1} |

`[ForgeMap]` works on both sides of a mapping. On a **destination** member it names the source member to read. On a **source** member it renames the member's lookup key and carries `DefaultValue`, `IgnoreIfNull`, `ShareReference`, and `Condition`. FKF527 is emitted only when the attribute's type isn't the source or destination of any forge method, so it can't do anything.

```csharp
// Both of these work — no FKF527
public class Person    { [ForgeMap("FullName")] public string Name { get; set; } = ""; }   // source side: key renamed
public class PersonDto { public string FullName { get; set; } = ""; }

public class Order     { public string Name { get; set; } = ""; }
public class OrderDto  { [ForgeMap("Name")] public string Title { get; set; } = ""; }   // destination side

// FKF527 — Draft isn't mapped from or to by any forge method
public class Draft { [ForgeMap("Other")] public string Name { get; set; } = ""; }
```

### FKF528 — [ForgeIgnore] has no effect

| | |
|--|--|
| **Severity** | Warning |
| **Category** | FreakyKit.Forge.MemberMatching |
| **Message** | [ForgeIgnore] on '{0}' has no effect: {1} |

`[ForgeIgnore]` excludes a member on the side(s) given by `Side` (default `Both`). On a source type it stops the member from being read — including as a step in a flattening path. On a destination type it stops the member from being assigned. FKF528 is emitted when that can't happen:

- the type isn't the source or destination of any forge method, or
- `Side = Source` on a type that is only ever a destination, or `Side = Destination` on a type that is only ever a source.

A type reached through a flattening path counts as a source: with `AllowFlattening = true`, every type reachable by property navigation from the method's source type (up to the 10-level limit) is read by the generated code, so `[ForgeIgnore]` on `Address.City` is not reported when it stops `Address.City` from being flattened into `AddressCity`.

```csharp
// Works — no FKF528: Secret is never read from Person
public class Person { [ForgeIgnore] public string Secret { get; set; } = ""; }

// FKF528 — Person is only used as a source, so a destination-side ignore does nothing
public class Person { [ForgeIgnore(Side = ForgeIgnoreSide.Destination)] public string Secret { get; set; } = ""; }
```

---

## Dictionary Mapping

| ID | Severity | Message |
|----|----------|---------|
| FKF700 | Error | Dictionary key type is not `string` — only `Dictionary<string, T>` is supported |
| FKF701 | Error | Unsupported dictionary value type (complex types, collections) |
| FKF702 | Error | `MissingKeyPolicy.ReturnNull` used on non-nullable destination type |
| FKF703 | Warning | Dictionary-to-object destination member can't be set after construction (get-only, `private set` or init-only) |

**FKF700** fires when a forge method has a dictionary parameter or return type with a non-string key type. Only `Dictionary<string, T>` variants are supported.

**FKF701** fires when the dictionary value type is a complex type that cannot be cast or parsed from the dictionary value.

**FKF702** fires when `MissingKeyPolicy.ReturnNull` is used but the destination property type is non-nullable. Use `MissingKeyPolicy.UseDefault` or `MissingKeyPolicy.Skip` instead.

**FKF703** fires when a dictionary-to-object method's destination has a member it can't assign. The generated method creates the object with `new T()` and then assigns each value it finds, so get-only, `private set` and `init` properties (and readonly fields) can't be filled that way. The member is skipped and keeps its initial value. Give it a `set` accessor if it should come from the dictionary.

```csharp
public class Settings
{
    public string Theme { get; init; } = "light";   // FKF703 — stays "light"
    public int Retries { get; set; }                 // filled from dict["Retries"]
}

[ForgeDictionary]
public static partial Settings FromDict(Dictionary<string, object> dict);
```

---

## Mapping Profiles (`[ForgeIncludes]`)

| ID | Severity | Message |
|----|----------|---------|
| FKF533 | Error | Included class in `[ForgeIncludes]` not found |
| FKF534 | Error | Included class not decorated with `[Forge]` |
| FKF535 | Error | Circular `[ForgeIncludes]` detected (self-include or transitive cycle) |
| FKF536 | Warning | No compatible method found in the included class |
| FKF537 | Info | Local assignment shadows an inherited assignment |
| FKF538 | Error | `[ForgeIncludes]` on a class without `[Forge]` |
| FKF539 | Info | Inherited assignment skipped — destination member not on the consuming type |
| FKF540 | Info | Inherited assignment skipped — constructor already provides the member |
| FKF541 | Info | Inherited init-only assignment skipped in an update method |
| FKF542 | Info | Inherited assignment deduplicated (diamond include) |
| FKF543 | Warning | A compatible included method has errors — none of its assignments are inherited |
| FKF547 | Warning | Inherited assignment skipped — it calls a profile mapper the consuming method has no counterpart for |

**FKF543** fires on the consuming forge method when an included profile method is type-compatible but cannot be generated itself, for example because its destination is an abstract class with no viable constructor. The profile method's own errors are reported separately; fix those and the assignments are inherited again.

**FKF547** applies to [generic profile methods](attributes.md#generic-profile-methods). An inherited assignment that calls one of the profile's `Func<TIn, TOut>` mappers calls the consuming method's mapper with the same types instead. When the consuming method has none (a non-generic consuming method has no mappers at all), that member isn't inherited and the consuming method maps it, or reports it, on its own:

```csharp
// Fields, which only the profile method maps (ShouldIncludeFields); a property the consuming method also sees
// would be its own type mismatch (FKF200) instead
public class Base<T> { public T Value = default!; public int Version; }
public class BaseDto<T> { public T Value = default!; public int Version; }
public class Derived : Base<int> { public string Name { get; set; } = ""; }
public class DerivedDto : BaseDto<string> { public string Name { get; set; } = ""; }

[Forge] public static partial class Profiles
{
    [ForgeMethod(ShouldIncludeFields = true)]
    public static partial BaseDto<TOut> ToBase<TIn, TOut>(Base<TIn> source, Func<TIn, TOut> map);
}

[Forge, ForgeIncludes(typeof(Profiles))]
public static partial class Forges
{
    public static partial DerivedDto ToDto(Derived source);   // FKF547 — Value needs a Func<int, string>; Version is inherited
}
```

See [attributes.md](attributes.md) for `[ForgeIncludes]` usage.

---

## Polymorphic Mapping

| ID | Severity | Message |
|----|----------|---------|
| FKF800 | Error | Polymorphic mapping method `{0}` not found in forge class or `[ForgeUses]` classes |
| FKF801 | Error | Polymorphic method return type `{0}` is not assignable to dispatch return type `{1}` |
| FKF802 | Error | Polymorphic source type `{0}` is not assignable to dispatch source parameter type `{1}` |
| FKF803 | Error | Unreachable polymorphic pattern: base type `{0}` appears before derived type `{1}` |
| FKF804 | Error | Incompatible `[ForgeMethod]` options on polymorphic dispatch method — non-default values not allowed |
| FKF805 | Error | `GenerateExpression = true` is not supported on polymorphic dispatch methods |
| FKF806 | Error | Duplicate derived source type `{0}` in `[ForgePolymorphic]` attributes |
| FKF807 | Error | `[ForgePolymorphic]` used on a method in a class without `[Forge]` |
| FKF808 | Error | Invalid `[ForgePolymorphic]` arguments — the derived type is not a named type (an array, pointer, type parameter, or `null`), or the method name is `null` |

Polymorphic dispatch methods generate a switch expression that dispatches to other forge methods based on the runtime type of the source parameter. The method itself performs no property mapping — it is pure dispatch. The default arm always throws `InvalidOperationException`.

**Ordering matters:** Arms are emitted in user-declared order. Place more-derived types first; a base type before a derived type makes the derived type unreachable (FKF803).
