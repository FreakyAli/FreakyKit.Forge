# Future Plans

Features and fixes under consideration for future versions of Forge. Each section includes enough detail to serve as a starting point for implementation.

## Type Classification

Every item in this document is classified by **Type** to help new contributors understand the nature and priority of each item:

| Type | Meaning | Impact | Examples |
|------|---------|--------|----------|
| **Feature** | New capability or attribute enhancement that extends Forge's functionality beyond current scope | Additive — users gain new mapping options or workflow capabilities | Tri-State ShareReference, Generic Methods |
| **Fix** | Correctness issue, missing validation, behavior bug, or limit enforcement affecting existing features | Blocking/Correctness — existing code may behave incorrectly; users may hit unvalidated edge cases | Circular ForgeUses Detection, Expression Nesting Depth Enforcement, Per-Member Accessibility Validation |
| **Documentation** | Gaps in docs, inaccurate examples, or unclear explanations that confuse users or new contributors | Clarity — improves developer experience and onboarding | Flattening Ambiguity Examples, Attribute Feature Interaction Matrix, Diagnostic Code Reference |
| **Test** | Test coverage gaps, missing edge-case validation, or test infrastructure improvements | Regression Prevention — ensures features stay correct as codebase evolves | ConditionalMappingTests Coverage, Null Handling Edge Cases, Compilation Error Checking |
| **Infrastructure** | CI/CD, NuGet packaging, project configuration, and tooling improvements that affect discoverability or contributor experience | Adoption — removes friction for new users and contributors | CHANGELOG, Code Coverage CI, PackageTags, global.json |

**How to use this guide:**
- **Fixes** should be prioritized over Features if they block users or cause incorrect behavior
- **Documentation** updates should accompany Features (you document what the feature does)
- **Test** additions should follow any Feature or Fix (validate that it works and stays working)
- New contributors reading this table can quickly understand: "This item is a Feature (additive, nice-to-have)" vs "This is a Fix (we should do this soon)"

**Pending Removal (marked for deprecation):**
- FKF507 diagnostic descriptor — kept for backward compatibility in v1.x, scheduled for removal in v2.0

## Priority Matrix

Each feature is prioritized using an **Impact × Effort** matrix:

- **P1 — Do first.** Critical bugs or high-impact features with low-to-medium implementation effort. Correctness, security, and infrastructure issues belong here.
- **P2 — Do next.** Either high-impact features requiring significant effort, or moderate-impact fixes/features with low effort.
- **P3 — Backlog.** Valuable features with open design questions, high complexity, or niche use cases. Need more design work before implementation.

| # | Feature | Priority | Impact | Effort | Notes |
|---|---------|----------|--------|--------|-------|
| 10 | Generic forge methods | P3 | High | High | Type parameter support |
| 26 | Fully qualified type names in generated code | P2 | Medium | Medium | Short names + copied usings break on same-named types in different namespaces |
| 27 | Flattening follow-ups | P3 | Low | Low | Silent skip on self-referential paths; FKF531 level count; FKF106 alongside FKF530 |
| 25 | Shared member-matching model | P2 | High | High | Generator and analyzer each re-implement matching; analyzer-owned diagnostics can drift from generated output |

> **Completed (removed from backlog):** #6 Polymorphic mapping, #8 Mapping profiles/inheritance (`[ForgeIncludes]`, FKF533–542), #11 CHANGELOG.md, #12 NuGet discoverability, #13 GitHub issue templates, #14 Code coverage CI, #15 Roslyn code fix providers (FKF003, FKF004, FKF002, FKF300), #17 Migration guides (AutoMapper, Mapperly, Mapster, Facet), #18 Project config files (global.json + .editorconfig), #15a Code fix providers (FKF109, FKF112, FKF525, FKF526), #16 Expand samples project (6 new samples: dictionary, projection, strict, ForgeUses, conditional, ShareReference), Orphaned attributes validation (FKF527/FKF528 now inspect forge method signatures), #21 .NET 10 benchmarks (core + 8 real-world scenarios, multi-TFM), #22 Eliminate silent skips (FKF021, FKF113, FKF204, FKF514, FKF543, FKF544, FKF808, nested FKF506), #23 Analyzer accessor-accessibility parity (FKF107/FKF108), #24 Nested forge classes in `[ForgeUses]`/`[ForgeIncludes]`, #19 `dotnet new forge-mapper` template, exhaustive flattening candidate collection, #20 EF Core integration sample

---

## P3 Features — Backlog

### 10. Generic Forge Methods — `P3`

**Type:** Feature — Type Parameterization

**Why**

Users frequently need to map generic wrapper types (`Result<T>`, `ApiResponse<T>`, `PagedList<T>`) where the wrapper is the same but the payload type varies. Currently users must write a separate method for each concrete type, which is pure boilerplate.

**Design**

Support type parameters on forge methods with deterministic nested type mapping discovery:

```csharp
public static partial ApiResponse<TDto> MapResponse<TEntity, TDto>(
    ApiResponse<TEntity> source) 
    where TDto : class;
// Generates:
// if (source.Data != null)
// {
//     __result.Data = MapResponse<Company, CompanyDto>(source.Data);
// }
// __result.StatusCode = source.StatusCode;
// __result.Message = source.Message;
```

**Type Parameter Resolution Rule (V1):**

When a nested member has type `TEntity` (a type parameter), the generator:
1. Identifies the corresponding type parameter `TDto` from the method signature
2. Emits a call to the **same generic method** with substituted type arguments
3. At call sites like `MapResponse<Person, PersonDto>(apiResp)`, the concrete types are `TEntity=Person, TDto=PersonDto`
4. If nested `Data` contains a `Company`, the generator looks for a **dedicated mapper** (e.g., `MapCompany`) for `Company -> CompanyDto`
   - If no dedicated mapper exists, emits FKF diagnostic and excludes the nested member
   - The generated call becomes `MapCompany(nestedData)`, NOT a generic wrapper like `MapResponse<Company, CompanyDto>`
5. Constraint validation ensures mapped types satisfy any where clauses on the dedicated mapper

**Forbidden patterns** (emit diagnostics):
- Nested member of unconstrained type parameter (no matching T_dto)
- Type parameter used in nested forging without a paired mapping parameter
- Circular type parameter chains

This is **self-recursive generic mapping only in V1** — no discovery of unrelated generic methods.

**Complexity**

High. Type parameter tracking through nested member resolution, validation of generic method availability at all instantiation points, code generation with preserved type parameter names, and circular dependency detection.

**Impact**

High. Enables generic mapping scenarios with zero boilerplate for wrapper types and generic DTOs.

**Files to Modify**

- `src/FreakyKit.Forge.Generator/ForgeGenerator.cs` — Parse type parameters, substitute in nested forge discovery, emit generic method calls with substituted type arguments
- `src/FreakyKit.Forge.Generator/Models/ForgeMethodModel.cs` — Add `IReadOnlyList<TypeParameter> TypeParameters`, add `TypeParameter[] TypeParameterMap` for tracking TEntity↔TDto pairs
- `src/FreakyKit.Forge.Diagnostics/ForgeDiagnostics.cs` — Diagnostics: unresolved type params, unpaired type parameters, constraint violations, missing generic overloads

**Suggested Approach**

1. In `ExtractMethod`, detect and parse type parameters; build TEntity↔TDto mapping from method signature
2. In nested forge discovery, when encountering a nested member of type `TParam` (a type parameter):
   - Look up the paired type parameter from the map (e.g., `TEntity` pairs with `TDto`)
   - Emit a call to the same method name with substituted type arguments: `MethodName<NestedType, PairedType>(nestedMember)`
   - Verify that overload exists (may be discovered in same pass or assumed to exist by caller)
3. Validate type parameters satisfy where clause constraints
4. In code generation, preserve type parameter names exactly as written in the method signature
5. For V1, do NOT support:
   - Cross-method generic discovery (e.g., calling a different generic method)
   - Inference of type parameters from usage (require explicit type arguments at call sites)
   - Partial generic application (all type parameters must be provided)
6. Emit diagnostics: unresolved type params, unpaired type parameters, missing generic overloads, constraint violations, circular type dependencies

---

## Technical Debt & Bug Fixes

Correctness bugs and usability improvements identified through code audit. Organized by subsystem.

### 26. Fully Qualified Type Names in Generated Code — `P2`

**Type:** Fix — Code Generation

**Why**

Generated code names types by their short name (`new PersonDto()`, `ToDto(Person source)`). The generator now copies the forge file's usings and imports the namespace of every type it names, which covers the usual layout (entities, DTOs, and mappers in different namespaces). It still fails when two types the generated code names share a short name in different namespaces (`Shop.Data.Order` and `Shop.Dtos.Order`) — the short name is ambiguous (CS0104) even though the user's own code may disambiguate with an alias.

**Design**

Emit `global::`-qualified names (`SymbolDisplayFormat.FullyQualifiedFormat`) everywhere the generated code names a type: method signatures, constructions, casts, collection fallbacks, inlined expression bodies, extension methods. Store the qualified name in the models next to (or instead of) the short name.

**Complexity**

Medium. Mechanical, but touches most codegen paths and changes the text of generated code, so many substring tests and every snapshot need updating.

**Files to Modify**

- `src/FreakyKit.Forge.Generator/ForgeGenerator.cs` and models — qualified names in codegen
- Generator tests and snapshots

---

### 27. Flattening Follow-Ups — `P3`

**Type:** Fix — Diagnostics / Edge Cases

**Why**

Found while reworking flattening candidate collection:
- **Silent skip on self-referential paths.** The cycle guard skips any path through the same type twice without a diagnostic, so `ParentParentName` over `Node.Parent.Parent.Name` maps nothing. The guard isn't needed for termination (the remaining key shrinks at every step) — remove it or report the skip.
- **FKF531 level count.** The message reports one more level than the docs describe (says "4 levels" for `Address.Coords.Point.Code`; docs say 3).
- **FKF106 alongside FKF530.** FKF106 ("mapped via flattening") is emitted even when FKF530 blocks generation.
- **`?? default!` on non-nullable strings** in flattened expressions still yields null; it's a no-op.

**Files to Modify**

- `src/FreakyKit.Forge.Generator/ForgeGenerator.cs` — `CollectFlatteningCandidates`, flattening caller block
- `tests/FreakyKit.Forge.Generator.Tests/FlatteningGeneratorTests.cs`

---

### 25. Shared Member-Matching Model — `P2`

**Type:** Fix — Architecture / Consistency

**Why**

The generator and the analyzer each implement member discovery and matching (accessibility, read-only detection, flattening, nested-forge lookup, constructor selection). Diagnostic ownership is now single-owner (`ForgeAnalyzer.GeneratorOwnedIds`, enforced by the analyzer test base), so users no longer see duplicates — but analyzer-owned diagnostics are still computed by the analyzer's own copy of the rules. When the copies disagree, an analyzer diagnostic can contradict the generated code. Examples found so far: setter accessibility (fixed), FKF041 init-only handling (fixed), enum → string treated as FKF200 (fixed by ownership). Flattening is a known remaining risk: the analyzer's `CanFlatten` is a simplified version of the generator's recursive resolver, so FKF100 can disagree with what was generated.

**Design**

Move member collection and matching into a shared, Roslyn-only library (or a shared source-included file) used by both the generator and the analyzer. The matcher returns a per-member decision record (mapped / flattened / skipped + reason). The generator turns decisions into code; the analyzer turns skip decisions into its diagnostics. Decisions come from one implementation, so they can't disagree.

**Complexity**

High. Touches most of the analyzer and the generator's extraction phase. Do it incrementally: member collection first, then matching, then flattening.

**Impact**

High. Removes the whole class of "the diagnostic says X but the generated code does Y" bugs.

**Files to Modify**

- New shared matcher (e.g. `src/FreakyKit.Forge.Matching/` source-included into both, since analyzers can't easily share runtime dependencies)
- `src/FreakyKit.Forge.Generator/ForgeGenerator.cs` — extraction uses the matcher
- `src/FreakyKit.Forge.Analyzers/ForgeAnalyzer.cs` — `CollectMembers`, `AnalyzeMemberMatching`, `CanFlatten` replaced by matcher calls

---
