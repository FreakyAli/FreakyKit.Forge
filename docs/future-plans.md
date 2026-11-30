# Future Plans

Features and fixes under consideration for future versions of Forge. Each section includes enough detail to serve as a starting point for implementation.

## Type Classification

Every item in this document is classified by **Type** to help new contributors understand the nature and priority of each item:

| Type | Meaning | Impact | Examples |
|------|---------|--------|----------|
| **Feature** | New capability or attribute enhancement that extends Forge's functionality beyond current scope | Additive — users gain new mapping options or workflow capabilities | Generic forge methods (#10) |
| **Fix** | Correctness issue, missing validation, behavior bug, or limit enforcement affecting existing features | Blocking/Correctness — existing code may behave incorrectly; users may hit unvalidated edge cases | Shared member-matching model (#25) |
| **Documentation** | Gaps in docs, inaccurate examples, or unclear explanations that confuse users or new contributors | Clarity — improves developer experience and onboarding | Wrong or outdated examples, missing reference entries |
| **Test** | Test coverage gaps, missing edge-case validation, or test infrastructure improvements | Regression Prevention — ensures features stay correct as codebase evolves | Missing runtime scenarios, untested diagnostics |
| **Infrastructure** | CI/CD, NuGet packaging, project configuration, and tooling improvements that affect discoverability or contributor experience | Adoption — removes friction for new users and contributors | Packaging, CI, templates |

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
| 10 | Generic forge methods | P3 | High | High | One declaration for all payload types; needs a design decision |
| 25 | Shared member-matching model | P2 | High | High | Generator and analyzer each re-implement matching; analyzer-owned diagnostics can drift from generated output |
| 28 | FKF527/FKF528 detection cost | P2 | Medium | Low | Scans every syntax tree for each `[ForgeMap]`/`[ForgeIgnore]` attribute on every edit |
| 29 | Strict mode and read-only matches | P3 | Medium | Low | Needs a decision: should `StrictMapping` fail on name matches the generator can't assign? |
| 31 | `[ForgeIncludes]` members in analyzer matching | P2 | Medium | Medium | False FKF100/FKF101 for members only an included profile maps |
| 32 | Implicit mode and hand-written partial bodies | P2 | Medium | Low | A forge-shaped partial with a user body gets a second generated body (CS0757), no Forge diagnostic |
| 30 | Diagnostic message style (RS1032) | P3 | Low | Low | Seven messages are single sentences ending in a period |

---

## P3 Features — Backlog

### 10. Generic Forge Methods — `P3`

**Type:** Feature — Type Parameterization

**Starting point**

Closed generic wrappers can be mapped with one method per payload type (`ApiResponse<PersonDto> ToPersonResponse(ApiResponse<Person> source)`); a forge method that declares its own type parameters is rejected with FKF021. This item is about a single declaration for all payload types.

**Why**

Projects with several payload types (`Result<T>`, `ApiResponse<T>`, `PagedList<T>`) repeat the same wrapper method once per payload. The goal is one declaration for the wrapper.

**The design question (needs a decision before implementation)**

Inside an open generic method the generator can't know which forge method maps `TIn` to `TOut` — that's only known per call site. Options:

- **A. Mapper delegate parameter.** `ApiResponse<TOut> Map<TIn, TOut>(ApiResponse<TIn> source, Func<TIn, TOut> map)`. The generator maps the wrapper's own members and calls `map` for every `TIn`-typed member (`Data = map(source.Data)`, `Items = source.Items.Select(map).ToList()`). Type-safe, no reflection, works with any payload mapper including lambdas; needs a new method shape (two parameters, non-void return). Not expressible as an EF projection.
- **B. Declared instantiations.** One attribute lists the payload pairs (`[ForgeInstantiate(typeof(Person), typeof(PersonDto))]`, ...) and the generator emits a closed overload per pair. No new runtime shape and projections still work; the list has to be maintained.
- **C. Runtime dispatch on `TIn`.** Generate a type switch over the class's forge methods. Fragile, boxes value types, and fails at runtime instead of build time — not recommended.

Recommendation: **A** for V1 (smallest surface, no attribute bookkeeping), with **B** as a follow-up if projections over generic wrappers are needed.

**Complexity**

High. A new method shape, type-parameter tracking through member matching (including `List<TIn>` → `List<TOut>`), and diagnostics for unmapped `TIn` members, constraint mismatches, and invalid shapes.

**Files to Modify**

- `src/FreakyKit.Forge.Generator/ForgeGenerator.cs` — method-shape detection (`IsForgeMethodShape`, `GetForgeMethodShapeViolation`), `ExtractForgeMethod`, member matching for type-parameter members
- `src/FreakyKit.Forge.Generator/Models/ForgeMethodModel.cs` — type parameters and the mapper parameter
- `src/FreakyKit.Forge.Diagnostics/ForgeDiagnostics.cs` — new diagnostics for generic-specific failures
- `src/Shared/ForgeMatching.cs` — if matching of type-parameter members is shared with the analyzer

---

## Technical Debt & Bug Fixes

Correctness bugs and usability improvements identified through code audit. Organized by subsystem.

### 25. Shared Member-Matching Model — `P2`

**Type:** Fix — Architecture / Consistency

**Why**

The generator and the analyzer each have their own implementation of member collection (the loop over a type's members that builds the key → member map, with its per-member diagnostics), nested-forge and converter lookup, and constructor selection. The per-member rules those loops call (accessibility, `[ForgeMap]` names, read-only/init-only detection) live in `ForgeMatching.cs`; the loops themselves don't. Analyzer-owned diagnostics (FKF100, FKF101, FKF107, FKF108, FKF300, FKF110/FKF111) are computed from the analyzer's copy, so whenever the two copies disagree a diagnostic can contradict the generated code. `src/Shared/ForgeMatching.cs` (linked into both) is where shared rules go.

**Design**

Move each remaining matching step into `src/Shared/ForgeMatching.cs` (source-included into both projects — analyzers can't easily share a runtime dependency). The matcher returns a per-member decision record (mapped / flattened / skipped + reason). The generator turns decisions into code; the analyzer turns skip decisions into its diagnostics. Decisions come from one implementation, so they can't disagree.

**Complexity**

High. Touches most of the analyzer and the generator's extraction phase. Do it incrementally, one step per change: member collection, then nested-forge and converter lookup, then constructor selection.

**Impact**

High. Removes the whole class of "the diagnostic says X but the generated code does Y" bugs.

**Files to Modify**

- `src/Shared/ForgeMatching.cs` — move the remaining matching steps here
- `src/FreakyKit.Forge.Generator/ForgeGenerator.cs` — extraction uses the matcher
- `src/FreakyKit.Forge.Analyzers/ForgeAnalyzer.cs` — `CollectMembers`, `AnalyzeMemberMatching`, `NestedForgeExists` replaced by shared calls

---

### 28. FKF527/FKF528 Detection Cost — `P2`

**Type:** Fix — Performance

**Why**

The FKF527 (`[ForgeMap]` has no effect) and FKF528 (`[ForgeIgnore]` has no effect) checks run in the generator's per-attribute pipelines. For each attributed member, `GetForgeTypeUsage` walks every syntax tree in the compilation and binds every class to find forge methods, then walks the property graph of every flattening-enabled source type. Those transforms re-run on every edit, so the cost is attributes × files per keystroke — noticeable in large solutions with many annotated DTOs, and at odds with the incremental-caching work.

**Design**

Build the "which types are used as a forge source/destination" set once per compilation (a `CompilationProvider`-derived step, or reuse the forge-class pipeline's output), and combine the attribute pipelines with it so each attribute is a set lookup. Keep the outputs equatable so unchanged attributes stay cached.

**Files to Modify**

- `src/FreakyKit.Forge.Generator/ForgeGenerator.cs` — `DetectForgeMapOnSourceMember`, `DetectForgeIgnoreOnSourceMember`, `GetForgeTypeUsage`, the two pipelines in `Initialize`
- `tests/FreakyKit.Forge.Generator.Tests/IncrementalCachingTests.cs` — caching assertions for the attribute pipelines

---

### 29. Strict Mode and Read-Only Matches — `P3`

**Type:** Fix — Behavior (needs a decision)

**Why**

`StrictMapping = true` turns unmapped members into errors (FKF110/FKF111). A destination member that matches a source member by name but can't be assigned — get-only, `private set`, init-only in an update method — is reported as FKF107 (Info) and is *not* escalated, so strict mode passes even though that member is never mapped. That's consistent across get-only and `private set` today, but it's arguably not what "strict" promises.

**Design options**

- Escalate FKF107 to an error under `StrictMapping` (new strict-mode ID, like FKF110/FKF111).
- Keep current behavior and document it in the strict-mode section.

**Files to Modify**

- `src/FreakyKit.Forge.Analyzers/ForgeAnalyzer.cs` — `AnalyzeMemberMatching` (FKF107 branch)
- `src/FreakyKit.Forge.Diagnostics/ForgeDiagnostics.cs`, `docs/diagnostics.md` — if a new strict-mode diagnostic is added

---

### 30. Diagnostic Message Style (RS1032) — `P3`

**Type:** Fix — Diagnostic Text

**Why**

Building `FreakyKit.Forge.Diagnostics` reports RS1032 for seven descriptors (FKF505, FKF800–FKF804, FKF806): single-sentence messages that end in a period. It's cosmetic, but it keeps the build output noisy and the messages inconsistent with the rest.

**Design**

Drop the trailing period (or make them two sentences). Message text changes are user-visible, so do it in one release and note it in the CHANGELOG; check tests that assert message text.

**Files to Modify**

- `src/FreakyKit.Forge.Diagnostics/ForgeDiagnostics.cs`, `docs/diagnostics.md`, `docs/attributes.md` (polymorphic table)

---

### 31. `[ForgeIncludes]` Members in Analyzer Matching — `P2`

**Type:** Fix — Analyzer / Consistency

**Why**

The analyzer matches members without looking at included profiles. A destination member that only an included profile maps (e.g. the profile flattens `Audit.CreatedBy` into `AuditCreatedBy`) is reported as FKF100 ("left at its default value"), and the source member it reads as FKF101 (unused), although the generated code assigns it. Users see warnings that contradict the output and may "fix" a working mapping.

**Design**

Treat the destination keys assigned by included profile methods as mapped, and their source members as used, using the same profile resolution the generator uses for FKF533–FKF542 (included class lookup, compatible method by type hierarchy, local-assignment shadowing). Part of the shared matcher (#25) if done after it.

**Files to Modify**

- `src/FreakyKit.Forge.Analyzers/ForgeAnalyzer.cs` — `AnalyzeMemberMatching` (FKF100/FKF101)
- `src/Shared/ForgeMatching.cs` — if profile resolution is shared
- `tests/FreakyKit.Forge.Analyzers.Tests` — profile-only member: no FKF100/FKF101

---

### 32. Implicit Mode and Hand-Written Partial Bodies — `P2`

**Type:** Fix — No Silent Skips

**Why**

In `ForgeMode.Implicit`, every forge-shaped `static partial` method is generated. If the user already wrote a body for one (to map it by hand), the generator emits a second implementation and the build fails with CS0757/CS0121 — with no Forge diagnostic saying why. Explicit mode avoids it because the method has no `[ForgeMethod]`.

**Design**

Skip partial methods that already have an implementation part (`PartialImplementationPart != null`, or a bodied declaration in user syntax) and report an Info diagnostic that names the method and says it is implemented by hand. Add a runtime scenario: implicit class with one hand-written forge-shaped method builds and runs.

**Files to Modify**

- `src/FreakyKit.Forge.Generator/ForgeGenerator.cs` — forge method selection in implicit mode
- `src/FreakyKit.Forge.Diagnostics/ForgeDiagnostics.cs`, `AnalyzerReleases.Unshipped.md`, `docs/diagnostics.md` — new diagnostic
- `tests/FreakyKit.Forge.Integration.Tests/Runtime/` — scenario

---
