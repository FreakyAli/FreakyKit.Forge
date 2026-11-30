# Installation

## The short version

Add one package and you're done:

```xml
<ItemGroup>
    <PackageReference Include="FreakyKit.Forge.Generator" Version="1.5.0" />
</ItemGroup>
```

`Generator` writes your mapping method bodies at compile time. It depends on `FreakyKit.Forge.Analyzers` (104 build-time diagnostics plus code fixes) and `FreakyKit.Forge` (core attributes), so NuGet brings both in — you never add them separately. Listing `FreakyKit.Forge.Analyzers` explicitly as well is harmless; the analyzer is loaded once.

> **1.5.0 and earlier:** the Generator package does not depend on the analyzer yet. Add `<PackageReference Include="FreakyKit.Forge.Analyzers" Version="1.5.0" />` too, or diagnostics that only the analyzer reports (FKF002, FKF010, FKF100, FKF107, FKF300, …) won't appear.

---

## Package decision guide

| Package | When to install |
|---------|----------------|
| `FreakyKit.Forge.Generator` | Always — this is what generates the code |
| `FreakyKit.Forge.Analyzers` | Not needed — comes with Generator (add it yourself on 1.5.0 and earlier) |
| `FreakyKit.Forge` | Never directly — it comes for free via Generator |
| `FreakyKit.Forge.Conventions` | Only if you want naming convention helpers (see below) |
| `FreakyKit.Forge.Diagnostics` | Only if you're building your own Roslyn analyzers or tools on top of Forge |
| `FreakyKit.Forge.Templates` | Optional — `dotnet new install` it for the `forge-mapper` template (see below) |

---

## Dependency graph

```
FreakyKit.Forge.Generator  ──▶  FreakyKit.Forge.Analyzers   (analyzer + code fixes)
          │                               │
          └───────────────┬───────────────┘
                          ▼
                   FreakyKit.Forge             (core attributes)
```

`FreakyKit.Forge.Diagnostics` (the shared descriptors) is bundled inside both the Generator and Analyzers packages rather than being a NuGet dependency. NuGet restores everything else transitively — you only reference `FreakyKit.Forge.Generator`.

---

## Turning diagnostics down

The analyzer comes with the generator. To quiet a specific diagnostic, set its severity in `.editorconfig` rather than removing the package:

```ini
[*.cs]
dotnet_diagnostic.FKF101.severity = none
```

---

## Optional: scaffold mappers with `dotnet new`

```bash
dotnet new install FreakyKit.Forge.Templates
dotnet new forge-mapper -n Person --source Person --destination PersonDto
```

Creates `PersonForges.cs` — a `[Forge]` class with `ToPersonDto(Person source)` in your project's root namespace. Options:

| Option | Adds |
|---|---|
| `--update` | `UpdatePersonDto(Person source, PersonDto destination)` — copies onto an existing object |
| `--expression` | `GenerateExpression = true`, so you also get `ToPersonDtoExpression` for `IQueryable.Select` |
| `--collection` | `ToPersonDtoList(List<Person> source)` |

The template only writes the declarations; `FreakyKit.Forge.Generator` still needs to be referenced by the project. The namespace comes from the project's `RootNamespace`; in a project that has never been built or restored, `dotnet new` can't evaluate it and falls back to `MyApp` — build once (or pass `--project <path.csproj>`) and run it again.

---

## Optional: naming conventions

The conventions package provides advisory helpers for naming forge classes and methods:

```xml
<PackageReference Include="FreakyKit.Forge.Conventions" Version="1.5.0" />
```

```csharp
ForgeConventions.ForgeClassName("Person")      // → "PersonForges"
ForgeConventions.ForgeMethodName("PersonDto")  // → "ToPersonDto"
```

This package has no dependency on `Generator` or `Analyzers` — it's a standalone utility with no build-time behaviour.

---

## Advanced: custom Roslyn tooling

Install `FreakyKit.Forge.Diagnostics` directly only if you're writing your own Roslyn analyzer or source generator that needs to reference Forge's diagnostic IDs (FKF001–FKF702):

```xml
<PackageReference Include="FreakyKit.Forge.Diagnostics" Version="1.5.0" />
```

Most users never need this — it's already bundled inside both `Generator` and `Analyzers`.

---

## Local development (without NuGet)

If you're building from source instead of using the NuGet packages, add these project references:

```xml
<ItemGroup>
    <ProjectReference Include="path/to/FreakyKit.Forge" />
    <ProjectReference Include="path/to/FreakyKit.Forge.Analyzers"
                      OutputItemType="Analyzer"
                      ReferenceOutputAssembly="false" />
    <ProjectReference Include="path/to/FreakyKit.Forge.Generator"
                      OutputItemType="Analyzer"
                      ReferenceOutputAssembly="false" />
</ItemGroup>
```

`OutputItemType="Analyzer"` and `ReferenceOutputAssembly="false"` tell MSBuild to treat these as build-time tools rather than runtime dependencies. You do not need to reference `FreakyKit.Forge.Diagnostics` separately — it is already referenced by the Analyzers and Generator projects.
