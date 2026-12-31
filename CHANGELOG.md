# Changelog

All notable changes to Forge are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- `samples/FreakyKit.Forge.Samples.EFCore`: ASP.NET Core Minimal API + EF Core 8/Sqlite sample using projection expressions end to end (flat, flattened, nested, collection), with a `/sql` endpoint showing the query behind each
- `FreakyKit.Forge.Templates` package with a `dotnet new forge-mapper` item template (`--source`, `--destination`, `--update`, `--expression`, `--collection`)
- Runtime scenario tests (`tests/FreakyKit.Forge.Integration.Tests/Runtime/`): generated mappers are compiled, loaded, and executed, and their output is asserted — every `docs/patterns.md` recipe, nullable-reference-type variants, and feature combinations
- `[ForgeIncludes]` attribute for mapping profiles / inheritance — inherit base-type property assignments from other forge classes
- FKF533–FKF542 diagnostics for `[ForgeIncludes]` validation and merge feedback (not found, not forge, circular, no compatible method, shadowed, missing [Forge], dest member not found, constructor overlap, init-only in update, diamond dedup)
- `[ForgePolymorphic]` attribute for derived type dispatch via switch expressions
- FKF800–FKF807 diagnostics for polymorphic mapping validation
- Diagnostics for cases the generator previously skipped silently: FKF021 (`[ForgeMethod]` on an invalid method shape), FKF204 (unsupported source/destination type, e.g. array ↔ object), FKF543 (included profile method has errors, so nothing is inherited), FKF544 (flattening name match with a type mismatch), FKF808 (invalid `[ForgePolymorphic]` arguments), FKF113 (private/protected member with a same-named counterpart is not accessible to generated code), FKF514 (`GenerateExpression = true` but no expression property generated — collection/dictionary methods, or every member excluded)
- Generic forge methods: one declaration maps a generic wrapper for every payload type. The method declares type parameters and takes the source followed by one `Func<TIn, TOut>` mapper per type pair (`ApiResponse<TOut> ToResponse<TIn, TOut>(ApiResponse<TIn> source, Func<TIn, TOut> map)`); the generator maps the wrapper's own members and calls a mapper for payload members (null values aren't passed to it), collection elements, dictionary values and constructor parameters. Collection and dictionary projections can be generic; constraints are repeated on the implementation and the generic extension forwarder; generic before/after hooks are called. Update methods can be generic (`void Apply<TIn, TOut>(Box<TIn> source, Box<TOut> dest, Func<TIn, TOut> map)`). The analyzer decides members with the same mappers. A `Nullable<T>` value isn't passed to a mapper either; the extension forwarder passes its type arguments explicitly (a type parameter only the return type mentions works); a generic hook is matched by inferring its type arguments, so its type parameters may have other names; generic methods aren't nested forge candidates
- Generic methods in `[ForgeIncludes]` profiles are inherited: the profile method's type arguments are inferred from the consuming method's source and destination types (or a base type / interface of them with the same generic definition), and the profile is decided for those types. An inherited assignment that calls a profile mapper calls the consuming method's mapper with the same types; a profile that can't be constructed (type parameter not inferred, inferred two ways, or constraint broken) doesn't apply. Constraints are checked with the inferred types in place, including ones that mention other type parameters (`where T : IComparable<T>`, `where TOut : TIn`), and a consuming method's type parameter meets them through its own constraints. Each consuming method gets its own constructed profile, so type parameters that share a name but not constraints don't share generated code
- FKF547 (Warning): an inherited assignment calls a generic profile's mapper and the consuming method has no mapper with the same types, so that member isn't inherited
- FKF114 (Error): with `StrictMapping = true`, a destination member that matches a source member by name but can't be assigned (get-only, `private set`, readonly field, init-only in an update) fails the build. Without strict mapping it stays FKF107 (Info)
- FKF545 (Error): a generic forge method uses `GenerateExpression`, `[ForgePolymorphic]` or dictionary ↔ object conversion, which generic methods don't support
- FKF546 (Warning): a mapper parameter of a generic forge method is never called
- FKF022 (Info): a forge-shaped partial declaration in an implicit-mode class has a hand-written implementation part, so Forge doesn't generate it. It gets no extension forwarder, isn't inherited through `[ForgeIncludes]` and isn't an overload of generated methods; generated methods can still call it as a nested forge method
- FKF703 (Warning): a dictionary-to-object destination member is get-only or `init`-only. The method assigns after `new T()`, so the member is skipped and keeps its initial value; previously the generated code didn't compile (CS0200/CS8852)
- FKF506 now reports members dropped while inlining nested forge methods into an expression property, with the full member path (e.g. `Address.Zip`) and a specific reason; previously these were dropped silently. FKF506/FKF508/FKF509 from expression inlining now carry the forge method's source location
- Code fix providers: FKF109 (remove conflicting `[ForgeMap]`), FKF112 (remove self-referencing `[ForgeMap]`), FKF524/FKF525/FKF526/FKF538 (add missing `[Forge]` to class)
- Migration guides: [AutoMapper](docs/migrate-from-automapper.md), [Mapperly](docs/migrate-from-mapperly.md), [Mapster](docs/migrate-from-mapster.md), [Facet](docs/migrate-from-facet.md)
- 6 new sample demos: dictionary mapping, expression projection, strict mapping, ForgeUses cross-class sharing, conditional mapping, ShareReference
- Project config: `global.json` (SDK 9.0.x) and `.editorconfig`
- .NET 10 benchmarks: core synthetic (10 scenarios) and real-world (8 scenarios) with multi-TFM `net8.0;net10.0`

### Changed

- `FreakyKit.Forge.Generator` now depends on `FreakyKit.Forge.Analyzers`, so a single `PackageReference` installs the generator, analyzer, and code fixes. Projects that already reference both packages keep working (the analyzer is loaded once). Several "member skipped" diagnostics are analyzer-only, so generator-only installs previously lost them
- `[ForgeMap(Condition = ...)]` methods may take a base class or interface of the source type (`bool HasStatus(EntityBase source)` for a `Person : EntityBase` source); previously the parameter had to be exactly the source type (FKF511)
- Condition method lookup also searches `[ForgeIncludes]` profile classes, after the forge class and its `[ForgeUses]` classes, so a condition declared on a profile works for the derived forges that include it
- The generator and the analyzer collect a type's members, look up converters and nested forge methods, select the destination constructor, and decide each member (constructor-bound, read-only, matched and how, flattened, unmatched) through one shared implementation (`src/Shared/ForgeMatching.cs`), so the analyzer's member diagnostics (FKF100, FKF101, FKF102, FKF103, FKF107, FKF108, FKF109, FKF110, FKF111, FKF112, FKF202, FKF300) come from the same decisions as the generated code
- A collection or dictionary member whose elements / values only a nested forge method could map, with `AllowNestedForging` off, behaves like any member that needs a disabled nested forge method: FKF300 and the member is skipped. Previously the generator reported FKF200 (an error) and generated nothing for the class
- A dictionary-to-object destination property with a `private set` is reported as FKF703 (it keeps its initial value); previously it was left out without a diagnostic
- FKF503 (destination type is abstract, an interface, or a static class) is reported by the generator instead of the analyzer, and replaces the FKF502 the generator used to report next to it
- Constructor parameters match source members ignoring nullable reference annotations at every level (`List<string?>` source → `List<string>` parameter), as member matching already did
- FKF021: a generic method with `[ForgeMethod]` is reported only when it isn't a valid generic forge method (a parameter after the source, or after the destination for an update method, that isn't a `Func<TIn, TOut>`, or two mappers for one type pair); previously every generic method was
- `StrictMapping = true` now fails on a name match the generated code can't assign (FKF114, Error); previously it was reported as FKF107 (Info) and strict mode passed with the member never mapped. Builds that relied on this need a setter, a constructor parameter or `[ForgeIgnore]` on the member
- A `[Forge]` class with no forge methods to generate no longer produces an empty generated file
- FKF527/FKF528 (`[ForgeMap]` / `[ForgeIgnore]` has no effect) look the type up in a table of forge source/destination types built once per compilation and cached between edits; previously every attributed member walked every syntax tree on every edit
- FKF505 and FKF800–FKF804, FKF806 messages no longer end with a period, like the rest of Forge's single-sentence messages (RS1032). Only the message text changes; IDs and severities don't

### Fixed

**Generated code**

- Parameter names that are C# keywords (`@event`, `@class`) are written escaped in the generated method and the extension forwarder; they were written bare and failed to compile
- A parameter named `x` (or `__kvp`) no longer clashes with the generated `Select(x => ...)` lambda (or dictionary entry variable): the temporary takes another name (`__x1`)
- A `[ForgeMap(Condition = ...)]` method with overloads is called with the source cast to the validated overload's parameter type; the plain call could bind to a more specific overload with another return type, or be ambiguous between two interface overloads (CS0121)
- Constructors with array (or other non-named-type) parameters are used: the parameter-type accessibility check treated `int[]` as inaccessible, so the constructor was rejected with FKF502
- An abstract destination with a public constructor no longer generates `new Dest()` (CS0144); generation stops with FKF503
- A `private` nested forge method on a `[ForgeUses]` class is no longer called from the consuming class (the generated code failed with CS0122); like converters, only methods the consuming class can access are used, otherwise the member is reported as FKF200
- `[ForgeMap]` options (`IgnoreIfNull`, `IgnoreIfDefault`, `DefaultValue`, `ShareReference`, `Condition`) on a member declared on a **base type** of the source or destination are applied; previously only members declared on the type itself were read, and inherited options were silently ignored
- Generated code names a type `global::`-qualified when its short name would be ambiguous (e.g. `Shop.Data.Order` and `Shop.Contracts.Order` in one mapping, or a same-named type in an imported namespace) and for nested types (`Models.PersonDto`). Previously these failed with CS0104/CS0246. Unambiguous names stay short, so other generated code is unchanged
- `[ForgeMap(DefaultValue = SomeEnum.Member)]` works for members other than the first: the fallback was emitted as the underlying integer, which only converts implicitly when it is 0 (CS0029)
- `float`/`double`/`decimal` `DefaultValue` literals are generated with invariant culture; on machines using ',' as the decimal separator they were emitted as `1,5d` and failed to compile
- Generated code no longer fails with CS0246 when entities, DTOs, and the forge class are in different namespaces: the generated file carries over the forge file's `using` directives and imports the namespaces of the types it names
- Generator output is now cached between edits: the per-class pipeline result has value equality and carries equatable `DiagnosticInfo` instead of `Diagnostic`. Previously every edit regenerated every forge class in the IDE
- Forge classes nested inside another class can now be referenced from `[ForgeUses]` and `[ForgeIncludes]`. Previously they were reported as not found (FKF520/FKF533) because their display name was looked up as a metadata name
- `[ForgeConverter]` methods discovered through `[ForgeUses]` are now called with their fully qualified class name; previously the generated call was unqualified and failed to compile (`CS0103`)
- `IsInitOnlyMember` now walks the inheritance chain — previously, init-only properties inherited from a base type were not detected, causing invalid generated code (`CS8852`)
- A get-only destination property declared on a base class is no longer assigned (CS0200). Read-only and init-only detection searches base types and uses the most-derived declaration, so a derived `new` property with a setter is still mapped
- Two files of the same partial forge class can define the same `using` alias differently. Aliases were copied into the generated file, where the duplicate failed with CS1537; they're no longer copied (generated code never refers to them)
- `internal` members of an assembly that grants the forge assembly `[InternalsVisibleTo]` are mapped. They were treated as inaccessible and skipped
- A forge-shaped declaration with a separate hand-written implementation part no longer gets a second, generated body (the build failed with CS0757/CS0121 and no Forge diagnostic). In implicit mode it's skipped with FKF022; with `[ForgeMethod]` (either mode) the analyzer reports FKF020 on the body
- FKF527/FKF528 (`[ForgeMap]` / `[ForgeIgnore]` has no effect) are no longer reported on a member of a generic type (`Envelope<T>`) that a forge method maps from or to as a constructed type (`Envelope<Person>`); types are now compared by generic definition
- Generated XML doc comments link generic types correctly (`<see cref="Dictionary{T1, T2}">Dictionary&lt;string, PersonDto&gt;</see>`); the cref used to carry the type arguments, which is invalid (CS1584/CS1658 with documentation generation on). Arrays, nullable types and tuples are shown as `<c>` text
- FKF314 (`NullFallback` has no effect on a value type) is no longer reported for a member whose type is an unconstrained type parameter, which can hold null
- An expression property that can't inline a hand-written nested forge method reports FKF506 with that reason, instead of saying the method is declared in another forge class
- A member an included `[ForgeIncludes]` profile assigns through something the consuming method can't use itself (e.g. the profile's own nested forge method, with `AllowNestedForging` on the profile method) no longer fails the consuming method with FKF200; the merged profile assignment maps it

**Analyzer**

- Create methods between two collections or two dictionaries (projections) no longer report the collection types' own members (`List<T>.Count`, `Capacity`, ...) as FKF107/FKF100/FKF101 (or their strict-mode errors)
- A destination member set through a constructor parameter with its name is no longer reported as FKF107 (FKF114 in strict mode) when `[ForgeMap]` gives the member another key
- A source member only a `[ForgeIncludes]` profile assignment reads is reported as unused (FKF101/FKF111) when the consuming method assigns that destination member itself, so the profile assignment isn't kept (FKF537); likewise for a later profile's duplicate assignment (FKF542)
- Members only an included `[ForgeIncludes]` profile maps (e.g. the profile flattens `Customer.Name` into `CustomerName`) are no longer reported as FKF100/FKF110, and the source members those assignments read no longer as FKF101/FKF111. Nor are they FKF300 when the consuming method has nested forging off
- A source member read by a `[ForgeMap]`-renamed constructor parameter (`Dst([ForgeMap("FullName")] string name)`) is no longer reported as unused (FKF101)

**Flattening**

- The analyzer reported a false FKF100 warning for every member mapped by flattening more than one level deep (e.g. `AddressCoordsLat` from `Address.Coords.Lat`), and with `StrictMapping = true` a false FKF110 *error* that failed the build. Flattening is now resolved by one shared implementation (`src/Shared/ForgeMatching.cs`) compiled into both the generator and the analyzer, so they can't disagree
- Flattening through a self-referencing type works (`ParentName`, `ParentParentName` over `Node.Parent`); a cycle guard silently skipped any path that revisited a type, even one level deep
- Flattening a value-type leaf through a nullable reference (`int AddressZipCode` from `Address?.ZipCode`) with `GenerateExpression = true` no longer fails to compile (CS0019)
- Flattened reference-type members no longer get a no-op `?? default!`, which EF translated into `COALESCE(x, NULL)` noise in SQL
- FKF531 reports the number of navigation levels (3 for `Address.Coords.Point.Code`), matching the docs; FKF106 is no longer emitted alongside the FKF530 error
- Flattening follows inherited properties (e.g. `City` declared on a base class of `Address`); previously they were silently skipped and the destination stayed empty. The analyzer's flattening check (FKF100/FKF043) matches
- Flattening collects every complete candidate path before deciding. FKF530 (ambiguous flattening, an error) used to fire whenever two property names were prefixes of the destination name, even when only one path actually resolved — blocking valid mappings. It now fires only when more than one complete, type-matching path resolves, and names the selected path. Depth overflow alongside a resolving path reports FKF532
- Flattening skips source properties marked `[ForgeIgnore]` (Both or Source side), which is the documented way to resolve FKF530. Previously it had no effect on flattening
- FKF530 message no longer says the longest prefix "was selected"; the documented fixes for FKF530 (dotted `[ForgeMap]`, source `[ForgeIgnore]`) didn't work and were replaced with ones that do
- Flattening a value-type leaf through two or more nullable references (`int ABCount` from `A?.B?.Count`) with `GenerateExpression = true` no longer fails to compile: each hop gets its own null guard
- Flattening no longer reads through a property whose getter the forge class can't call (`public Address Address { protected get; set; }`); the generated `source.Address?.City` didn't compile. The member is reported as unmapped (FKF100)
- A one-segment "flattening path" is no longer accepted. It let a destination member be filled from a source member that direct matching had excluded — e.g. dest `Name` from source `Name` renamed with `[ForgeMap("Title")]`
- With a `[ForgeMap]`-renamed source property as the first segment of a flattening path, the analyzer no longer reports that property as unused (FKF101)

**Nullable reference types**

- The analyzer's flattening and nested-forge checks ignore nullable reference annotations, like the generator (no false FKF100/FKF043 for `string? CustomerName`)
- Nullable reference annotations no longer block matching. With `<Nullable>enable</Nullable>` (the default for new projects), a member declared `Address?` couldn't use a nested forge method taking `Address` (false FKF200), `List<Address?>` elements couldn't be forged, and flattening into a `string?` destination silently left it unmapped. Nested-forge lookup, converter lookup, and flattening now ignore reference `?` annotations

**Expression projections**

- Expression projections no longer wrap collection members in a null check. EF couldn't translate it, so it fetched every child column client-side and joined the child table twice (N² rows). The imperative method keeps its null check; compiled and run in memory against a null collection, the expression now throws — use the method there
- Expression projections: a guarded nested-object member (`IgnoreIfNull`, `IgnoreIfDefault`, `Condition`) inside an inlined nested forge method was inlined unconditionally, diverging from the imperative method. It is now excluded with FKF506, matching top-level behavior
- A nested member whose nested mapper has nothing expressible (e.g. only a `[ForgeConverter]` member) is excluded with FKF506 instead of being projected as an empty `new T()`; if that leaves the projection empty, FKF514 is reported
- FKF506 for a nested-forge member with `IgnoreIfNull` is reported once instead of twice

**Analyzer and diagnostics**

- No false FKF107 for get-only members set through an `internal` constructor (or one with array parameters): the analyzer only considered public constructors when deciding which members the constructor sets
- FKF300 (nested forging disabled) is reported when the nested forge method is on a `[ForgeUses]` class; previously the analyzer only searched the forge class itself, so the member was skipped with no diagnostic. A converter on a `[ForgeUses]` class that handles the member no longer gets a false FKF300 from a local nested forge method
- Update methods whose destination's only settable members are inherited no longer lose all their analyzer diagnostics: the analyzer's FKF041 check looked only at members declared on the destination type and stopped analyzing the method
- FKF100/FKF101/FKF107/FKF300 messages show declared member names (`PasswordHash`) instead of lowercased lookup keys (`passwordhash`)
- FKF527/FKF528 no longer claim that `[ForgeMap]`/`[ForgeIgnore]` on a source member "has no effect" — both take effect there (key rename, `DefaultValue`, exclusion). They now fire only when the type isn't mapped by any forge method, or `Side` names a side the type is never used on
- The analyzer no longer reports FKF020 on `OnBefore*`/`OnAfter*` hook implementations
- 20 diagnostics (FKF020, FKF030, FKF040, FKF041, FKF105, FKF200, FKF201, FKF203, FKF400, FKF401, FKF500–FKF502, FKF800–FKF806) were reported by both the analyzer and the generator, so users saw each twice. Each now has a single owner (FKF020 → analyzer, the rest → generator)
- The analyzer reported a false FKF200 error for enum → string members, which the generator maps (FKF230). With FKF200 owned by the generator, the false error is gone
- FKF041 (update destination has no settable members) is now reported when every destination member is init-only; previously the generator produced an update method that assigned nothing
- Analyzer now applies the generator's accessibility rules to accessors: a destination with `private set`/`protected set` (or `internal set` from another assembly) is reported as read-only (FKF107) instead of being treated as mapped, and counts as non-settable for FKF041. Internal getters from another assembly now trigger FKF108. FKF107/FKF108 messages updated to say "accessible to the generated code"
- FKF107 is reported for read-only destination members inherited from a base class (`private set` or get-only on the base); they were skipped without a diagnostic
- FKF222 (duplicate converter) treats `string` and `string?` as the same type pair, like converter lookup does
- FKF528 is no longer reported for a `[ForgeIgnore]` on a type reached only through a flattening path (e.g. `Address.City`), where it does block the path. Removing it to clear the warning would have re-enabled the mapping
- FKF808 docs and message describe the actual check (the derived type isn't a named type, e.g. an array or type parameter); interfaces and structs are valid. The FKF530 description no longer suggests an after-hook alone, which doesn't resolve the ambiguity

**Docs**

- Hook examples in `docs/patterns.md` and the migration guides showed bodied hooks without a declaration, which doesn't compile (CS0759). They now declare, then implement
- README and installation guide: the 1.5.0 install example now lists both `Generator` and `Analyzers`; the single-package install applies after 1.5.0
- `docs/projections.md`: the "no null check" note applies to projected collections; copied same-type collections keep it. The `/sql` description matches what the sample shows

**Template and sample**

- `dotnet new forge-mapper --destination Contracts.PersonDto` generated `ToContracts.PersonDto(...)`, which doesn't compile. Types keep the qualified name; method names use the last segment (`ToPersonDto`)
- EF Core sample: each request's `DbContext` opens its own connection to a shared-cache in-memory database instead of all requests sharing one `SqliteConnection`, which Microsoft.Data.Sqlite doesn't support concurrently

**Tests**

- Runtime scenarios fail when the analyzer or generator throws (AD0001, CS8784/CS8785); those were warnings and passed unnoticed
- About 40 analyzer-test assertions about generator-owned diagnostics used analyzer-only helpers and could never fail. They now check generator output, and the analyzer-only helpers reject generator-owned IDs

## [1.5.0] - 2026-07-30

### Fixed

- Condition methods now resolved from included (`[ForgeUses]`) classes
- `Condition` and `IgnoreIfDefault` guards applied across all codegen paths: expression, update, and init-only

## [1.4.1] - 2026-07-27

### Fixed

- Documentation and test cleanup
- Minor consistency improvements

## [1.4.0] - 2026-07-26

### Added

- Conditional/Predicate Mapping on `[ForgeMap]` (`Condition`, `IgnoreIfDefault`)
- Cross-class nested forging via `[ForgeUses]`
- Multi-level deep flattening (recursive up to 10 levels)
- Dictionary mapping with `Dictionary<string, string>` parsing and key casing/missing key/null value policies
- Circular `[ForgeUses]` detection (transitive)
- Parameter type and constructor/converter accessibility validation

### Fixed

- String injection and null safety hardening in generated code
- `GetHashCode`/`Equals` contract on internal models
- NullFallback documentation and edge case handling

## [1.3.1] - 2026-07-09

### Added

- NullFallback support with `DefaultValue` on `[ForgeMap]`

### Fixed

- Circular dependency detection improvements
- String injection and null safety for generators
- Duplicate null fallback validation extracted to shared helper

## [1.3.1-pre] - 2026-07-04

### Added

- Snapshot testing infrastructure
- Default extension methods for DTOs (`GenerateExtensionMethods`)
- Enum-to-string mapping support

## [1.3.0] - 2026-07-01

### Added

- EF Core `IQueryable` projection expressions (`GenerateExpression = true`)
- Consistent analyzer and generator diagnostic checks

### Fixed

- Benchmark sorting and accuracy improvements

## [1.2.0-pre] - 2026-04-28

### Added

- Additional diagnostics for missing forge attributes
- Improved README structure and documentation

### Fixed

- Test coverage improvements

## [1.0.1] - 2026-03-24

### Added

- Benchmarks comparing Forge vs AutoMapper, Mapperly, and Mapster

## [1.0.0] - 2026-03-06

### Added

- Initial release
- `[Forge]` and `[ForgeMethod]` attributes for compile-time object mapping
- `[ForgeIgnore]` and `[ForgeMap]` for member control
- `[ForgeConverter]` for custom type conversion
- `ForgeMode.Implicit` and `ForgeMode.Explicit` mapping modes
- Nullable mapping support
- `IgnoreIfNull` conditional mapping
- `GeneratedCodeAttribute` on all generated methods
- Roslyn analyzer with build-time diagnostics
- Sample project

[Unreleased]: https://github.com/FreakyAli/FreakyKit.Forge/compare/v1.5.0...HEAD
[1.5.0]: https://github.com/FreakyAli/FreakyKit.Forge/compare/v1.4.1...v1.5.0
[1.4.1]: https://github.com/FreakyAli/FreakyKit.Forge/compare/v1.4.0...v1.4.1
[1.4.0]: https://github.com/FreakyAli/FreakyKit.Forge/compare/v1.3.1...v1.4.0
[1.3.1]: https://github.com/FreakyAli/FreakyKit.Forge/compare/v1.3.1-pre...v1.3.1
[1.3.1-pre]: https://github.com/FreakyAli/FreakyKit.Forge/compare/v1.3.0...v1.3.1-pre
[1.3.0]: https://github.com/FreakyAli/FreakyKit.Forge/compare/v1.2.0-pre...v1.3.0
[1.2.0-pre]: https://github.com/FreakyAli/FreakyKit.Forge/compare/v1.0.1...v1.2.0-pre
[1.0.1]: https://github.com/FreakyAli/FreakyKit.Forge/compare/v1.0.0...v1.0.1
[1.0.0]: https://github.com/FreakyAli/FreakyKit.Forge/releases/tag/v1.0.0
