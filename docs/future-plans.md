# Future Plans

Features and fixes under consideration for future versions of Forge. Each section includes enough detail to serve as a starting point for implementation.

## Type Classification

Every item in this document is classified by **Type** to help new contributors understand the nature and priority of each item:

| Type | Meaning | Impact | Examples |
|------|---------|--------|----------|
| **Feature** | New capability or attribute enhancement that extends Forge's functionality beyond current scope | Additive — users gain new mapping options or workflow capabilities | New attribute options, new method shapes |
| **Fix** | Correctness issue, missing validation, behavior bug, or limit enforcement affecting existing features | Blocking/Correctness — existing code may behave incorrectly; users may hit unvalidated edge cases | Strict mode and nested-forging skips (#33) |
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
| 33 | Strict mode and nested-forging skips | P3 | Medium | Low | Needs a decision: should `StrictMapping` fail on name matches skipped because `AllowNestedForging` is off (FKF300)? |

---

## Technical Debt & Bug Fixes

Correctness bugs and usability improvements identified through code audit. Organized by subsystem.

### 33. Strict Mode and Nested-Forging Skips — `P3`

**Type:** Fix — Behavior (needs a decision)

**Why**

`StrictMapping = true` turns unmapped members into errors (FKF110/FKF111), and a name match the generated code can't assign into FKF114. A destination member that matches a source member by name but needs a nested forge method while `AllowNestedForging` is off is reported as FKF300 (Warning) and skipped, and strict mode still passes, so the member is never mapped. That's the same gap FKF114 closed for read-only members.

**Design options**

- Escalate FKF300 to an error under `StrictMapping` (new strict-mode ID, like FKF114).
- Keep current behavior and document it in the strict-mode section (FKF300 already names the fix).

**Files to Modify**

- `src/FreakyKit.Forge.Analyzers/ForgeAnalyzer.cs` — `AnalyzeMemberMatching` (the `NestedDisabled` member decisions that report FKF300)
- `src/FreakyKit.Forge.Diagnostics/ForgeDiagnostics.cs`, `docs/diagnostics.md`, `docs/attributes.md` (`StrictMapping`) — if a new strict-mode diagnostic is added

---
