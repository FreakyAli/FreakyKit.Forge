# Analyzer

The Forge analyzer (`FreakyKit.Forge.Analyzers`) is a Roslyn diagnostic analyzer that validates forge declarations and reports warnings and errors at build time. It runs alongside the source generator but produces only diagnostics, not source code.

## Diagnostic ownership

Every diagnostic has exactly one owner, so you never see the same message twice. The analyzer evaluates the conditions below, but diagnostics marked **†** are *reported by the source generator* — the generator must detect them anyway to decide whether to generate, so it owns them:

FKF030, FKF040, FKF041, FKF105, FKF200, FKF201, FKF203, FKF400, FKF401, FKF500, FKF501, FKF502, FKF503, FKF800–FKF806.

The list lives in `ForgeAnalyzer.GeneratorOwnedIds`. The analyzer test base runs the generator alongside the analyzer on every test source and fails if any diagnostic ID comes from both. Both ship together — installing `FreakyKit.Forge.Generator` brings the analyzer — so every diagnostic reaches you either way.

## Shared matching rules

Every rule that decides whether or how a member maps is implemented once in `src/Shared/ForgeMatching.cs`, a source file compiled into both the analyzer and the generator:

- **Method shape** (`IsForgeMethodShape`, `GetSignatureShapeViolation`, `GetMappers`): which declarations are forge methods — create, update, and generic create/update with `Func<TIn, TOut>` mapper parameters.
- **Member collection** (`CollectMembers`): which members each side has, by lookup key (`[ForgeMap]` name or member name), and why the rest were left out (inaccessible, `[ForgeIgnore]`, no readable getter, fields excluded, duplicate key). Destination properties with a setter the generated code can't call (`private set`) are collected and decided as read-only.
- **Converter and nested forge lookup** (`FindConverter`, `FindNestedForge`): the forge class first, then `[ForgeUses]` classes, accessibility included.
- **Constructor selection** (`SelectConstructor`): which constructor the generated code calls and which members it sets (a parameter sets the member with its name, even one `[ForgeMap]` gives another key). Matching assumes the selected constructor sets that same-named member itself: it doesn't inspect the constructor body, so the generated code assigns the member nowhere else, even when the constructor leaves it unchanged.
- **The per-member decision** (`DecideMember`, `ClassifyPair`): constructor-bound, read-only, init-only in an update, matched (same type, nullable, generic-method mapper, enum, enum ↔ string, dictionary, collection, converter, implicit conversion, nested forge, nested forging disabled, incompatible), flattened, or unmatched.
- **`[ForgeIncludes]` profiles** (`FindCompatibleProfileMethods`, `TryConstructProfileMethod`, `CollectProfileAssignments`): which profile methods apply (a generic one constructed with type arguments inferred from the consuming types), the members they assign, and the source members they read. A member that needs a profile mapper the consuming method has no counterpart for isn't assigned (FKF547).

The generator turns these decisions into code and generator-owned diagnostics; the analyzer turns the same decisions into FKF100/FKF101/FKF107/FKF110/FKF111/FKF114/FKF202/FKF300. A diagnostic therefore never contradicts the generated code: a member a profile assigns isn't reported as unmapped, a source member only a constructor parameter or a kept profile assignment reads isn't reported as unused (one the consuming method's own assignment replaces doesn't count), a projection between two collections or dictionaries reports nothing about the collection types' own members, and a member skipped because nested forging is off is reported as FKF300 whether the nested forge method is needed for the member itself or for its collection elements / dictionary values.

## What It Checks

The analyzer validates every `[Forge]`-decorated static partial class and its forge methods.

### Class-Level Checks

| Check | Diagnostic |
|-------|-----------|
| Explicit mode is active | FKF001 (Info) |
| Private method inclusion is enabled | FKF011 (Info) |

### Method-Level Checks

| Check | Diagnostic |
|-------|-----------|
| Method has forge shape but no `[ForgeMethod]` in explicit mode | FKF002 (Warning) |
| Private forge method without `ShouldIncludePrivate` | FKF010 (Warning) |
| Method has an implementation body, or a `[ForgeMethod]` declaration has a hand-written implementation part | FKF020 (Error) |
| Forge-shaped method (implicit mode, no `[ForgeMethod]`) has a hand-written implementation part, so it isn't generated | FKF022 (Info) |
| Duplicate forge method names (overloading) | FKF030† (Error) |
| Update method shape detected | FKF040† (Info) |
| Update destination has no settable members | FKF041† (Error) |
| Before hook detected | FKF050 (Info) |
| After hook detected | FKF051 (Info) |
| `GenerateExpression = true` on update method | FKF504 (Error) |
| `GenerateExpression = true` with before/after hooks | FKF505 (Warning) |

### Member-Level Checks

| Check | Diagnostic |
|-------|-----------|
| Public field excluded (ShouldIncludeFields = false) | FKF400† (Warning) |
| Fields enabled on method | FKF401† (Info) |
| Member excluded via `[ForgeIgnore]` | FKF102 (Info) — reserved, not currently emitted |
| Custom mapping via `[ForgeMap]` | FKF103 (Info) — reserved, not currently emitted |
| `[ForgeMap]` target not found | FKF104 (Error) |
| Duplicate `[ForgeMap]` target | FKF105† (Warning) |
| Flattened mapping applied | FKF106 (Info) — emitted by generator only |
| Destination member has no source match | FKF100 (Warning) |
| Source member has no destination match | FKF101 (Warning) |
| Name match but incompatible types, no forge method | FKF200† (Error) |
| Nullable value type to non-nullable mapping | FKF201† (Warning) |
| Nullable mapping applied | FKF202 (Info) |
| Enum cast mapping | FKF210 (Info) |
| Enum name-based mapping | FKF211 (Info) |
| Enum member missing in destination | FKF212 (Warning) |
| Type converter used | FKF220 (Info) |
| Nested forge exists but AllowNestedForging is false | FKF300 (Warning) |
| Collection mapping applied | FKF310 (Info) |
| Member excluded from generated expression (custom converter, IgnoreIfNull, non-translatable materializer) | FKF506 (Info) |
| Circular nested forge in expression property | FKF507 (Error) |
| Deep nested-forge inlining (>4 levels) in expression property | FKF508 (Warning) |
| Expression nesting depth limit exceeded (≥7 levels) | FKF509 (Error) |

### Construction Checks

| Check | Diagnostic |
|-------|-----------|
| Multiple equally viable constructors | FKF500† (Error) |
| Constructor parameter can't be satisfied | FKF501† (Error) |
| No viable constructor | FKF502† (Error) |
| Destination type is abstract, an interface, or a static class | FKF503† (Error) |

## Type Mismatch Resolution

The analyzer mirrors the generator's resolution chain. When a name-matched pair has different types, the analyzer checks (in order):

1. Nullable compatibility (`T` ↔ `Nullable<T>`)
2. Enum-to-enum mapping
3. Collection type mapping (both sides are collection types)
4. Type converter (`[ForgeConverter]` method exists)
5. Nested forge method exists (reports `FKF300` if `AllowNestedForging` is false)
6. Incompatible types — no conversion applies. The **generator** reports this as `FKF200` (Error); the analyzer recognizes the case but doesn't report it, so the error appears once.

This ensures the analyzer diagnostics stay in sync with what the generator would actually produce.

## Generated Code Analysis

The analyzer is configured with `GeneratedCodeAnalysisFlags.None`, meaning it does not analyze generated code. This prevents false positives on the source generator's output.

## Orphan Body Detection

The analyzer detects a specific edge case: a user writes a partial method with a body that looks like a forge method but has no corresponding bodyless declaration. This is detected via syntax analysis (checking for the `partial` keyword modifier combined with a block or expression body) and reports `FKF020`.

Methods originating from generated files (`*.g.cs`) are excluded from this check.

## Hand-Written Implementations

A forge-shaped declaration that *does* have an implementation part you wrote (`ForgeMatching.GetHandWrittenImplementation`; implementations in `*.g.cs` files, such as the generator's own output, don't count) is never generated — the generator skips it, so there's no second body (CS0757). The analyzer explains why: FKF020 on the body when the declaration has `[ForgeMethod]`, FKF022 (Info) otherwise in implicit mode. Hooks and explicit-mode methods without `[ForgeMethod]` get neither. Hand-written methods are not analyzed for member diagnostics (FKF100, FKF101, …) and are left out of overload detection.

## Concurrent Execution

The analyzer supports concurrent execution (`EnableConcurrentExecution`) for performance in large solutions.
