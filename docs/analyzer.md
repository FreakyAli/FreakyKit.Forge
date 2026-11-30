# Analyzer

The Forge analyzer (`FreakyKit.Forge.Analyzers`) is a Roslyn diagnostic analyzer that validates forge declarations and reports warnings and errors at build time. It runs alongside the source generator but produces only diagnostics, not source code.

## Diagnostic ownership

Every diagnostic has exactly one owner, so you never see the same message twice. The analyzer evaluates the conditions below, but diagnostics marked **†** are *reported by the source generator* — the generator must detect them anyway to decide whether to generate, so it owns them:

FKF030, FKF040, FKF041, FKF105, FKF200, FKF201, FKF203, FKF400, FKF401, FKF500, FKF501, FKF502, FKF800–FKF806.

The list lives in `ForgeAnalyzer.GeneratorOwnedIds`. The analyzer test base runs the generator alongside the analyzer on every test source and fails if any diagnostic ID comes from both. Both ship together — installing `FreakyKit.Forge.Generator` brings the analyzer — so every diagnostic reaches you either way.

## Shared matching rules

Rules that decide whether or how a member maps are implemented once in `src/Shared/ForgeMatching.cs`, a source file compiled into both the analyzer and the generator. Today that covers flattening (path resolution, inherited properties, getter accessibility, `[ForgeIgnore]` on the source side, nullable-annotation-insensitive type comparison), member accessibility from the forge assembly (including `[InternalsVisibleTo]`), `[ForgeMap]` names, and read-only/init-only detection of destination members (base types included, most-derived declaration wins). So the analyzer's FKF100/FKF043/FKF110 decisions about flattened members, and its FKF107/FKF108 decisions about accessors, match what the generator produced. Other matching steps (the member-collection loop, nested-forge and converter lookup, constructor selection) still have separate implementations; moving them is tracked as #25 in the plan.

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
| Method has an implementation body | FKF020 (Error) |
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
| Destination type is abstract, an interface, or a static class | FKF503 (Error) |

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

## Concurrent Execution

The analyzer supports concurrent execution (`EnableConcurrentExecution`) for performance in large solutions.
