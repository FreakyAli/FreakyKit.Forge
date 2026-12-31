using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FreakyKit.Forge.Diagnostics;
using FreakyKit.Forge.Generator.Models;
using FreakyKit.Forge.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace FreakyKit.Forge.Generator;

/// <summary>
/// Incremental source generator for FreakyKit.Forge.
/// Generates partial method implementations for all valid forge methods.
/// Stops generation entirely on any Error diagnostic — no partial output on errors.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ForgeGenerator : IIncrementalGenerator
{
    /// <summary>Step names for incremental-caching tests (GeneratorDriverOptions.TrackIncrementalGeneratorSteps).</summary>
    internal static class TrackingNames
    {
        public const string ForgeClasses = "ForgeClasses";
        public const string Validation = "Validation";
        public const string TypeUsage = "TypeUsage";
    }

    // Depth limits for flattening and expression nesting
    private const int FlatteningDiagnosticThreshold = 3;
    private const int ExpressionNestingWarningThreshold = 4;
    private const int ExpressionNestingErrorThreshold = 7;

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // Pipeline: find static partial classes decorated with [Forge]
        var forgeClasses = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                "FreakyKit.Forge.ForgeAttribute",
                predicate: static (node, _) => node is ClassDeclarationSyntax cds &&
                    cds.Modifiers.Any(SyntaxKind.StaticKeyword) &&
                    cds.Modifiers.Any(SyntaxKind.PartialKeyword),
                transform: static (ctx, ct) => ExtractForgeClass(ctx, ct))
            .WithTrackingName(TrackingNames.ForgeClasses)
            .Where(static model => model is not null)
            .Select(static (model, _) => model!);

        context.RegisterSourceOutput(forgeClasses, static (spc, model) =>
        {
            // Emit all diagnostics first
            foreach (var diag in model.Diagnostics)
                spc.ReportDiagnostic(diag.ToDiagnostic());

            // Only generate source if there are no errors
            if (model.HasErrors) return;
            if (model.ClassModel is null) return;
            // Nothing to implement (e.g. a profile or [ForgeUses] class with only converters): no empty file
            if (model.ClassModel.Methods.Count == 0) return;

            var source = GenerateSource(model.ClassModel, spc.CancellationToken);
            spc.AddSource($"{model.ClassModel.FullyQualifiedName.Replace('.', '_').Replace('<', '_').Replace('>', '_')}.Forge.g.cs", SourceText.From(source, Encoding.UTF8));
        });

        // Validation pipeline: Find classes with [ForgeUses] but missing [Forge]
        var forgeUsesWithoutForge = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                "FreakyKit.Forge.ForgeUsesAttribute",
                predicate: static (node, _) => node is ClassDeclarationSyntax,
                transform: static (ctx, ct) => DetectForgeUsesMissingForge(ctx, ct))
            .WithTrackingName(TrackingNames.Validation)
            .Where(static diag => diag is not null)
            .Select(static (diag, _) => diag!);

        context.RegisterSourceOutput(forgeUsesWithoutForge, static (spc, diag) =>
        {
            spc.ReportDiagnostic(diag.ToDiagnostic());
        });

        // Validation pipeline: Find methods with [ForgeMethod] but missing [Forge] on containing class
        var forgeMethodWithoutForge = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                "FreakyKit.Forge.ForgeMethodAttribute",
                predicate: static (node, _) => node is MethodDeclarationSyntax,
                transform: static (ctx, ct) => DetectForgeMethodWithoutForge(ctx, ct))
            .WithTrackingName(TrackingNames.Validation)
            .Where(static diag => diag is not null)
            .Select(static (diag, _) => diag!);

        context.RegisterSourceOutput(forgeMethodWithoutForge, static (spc, diag) =>
        {
            spc.ReportDiagnostic(diag.ToDiagnostic());
        });

        // Validation pipeline: Find methods with [ForgeConverter] but missing [Forge] on containing class
        var forgeConverterWithoutForge = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                "FreakyKit.Forge.ForgeConverterAttribute",
                predicate: static (node, _) => node is MethodDeclarationSyntax,
                transform: static (ctx, ct) => DetectForgeConverterWithoutForge(ctx, ct))
            .WithTrackingName(TrackingNames.Validation)
            .Where(static diag => diag is not null)
            .Select(static (diag, _) => diag!);

        context.RegisterSourceOutput(forgeConverterWithoutForge, static (spc, diag) =>
        {
            spc.ReportDiagnostic(diag.ToDiagnostic());
        });

        // Validation pipeline: Find classes with [ForgeIncludes] but missing [Forge]
        var forgeIncludesWithoutForge = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                "FreakyKit.Forge.ForgeIncludesAttribute",
                predicate: static (node, _) => node is ClassDeclarationSyntax,
                transform: static (ctx, ct) => DetectForgeIncludesMissingForge(ctx, ct))
            .WithTrackingName(TrackingNames.Validation)
            .Where(static diag => diag is not null)
            .Select(static (diag, _) => diag!);

        context.RegisterSourceOutput(forgeIncludesWithoutForge, static (spc, diag) =>
        {
            spc.ReportDiagnostic(diag.ToDiagnostic());
        });

        // Validation pipeline: Find methods with [ForgePolymorphic] but missing [Forge] on containing class
        var forgePolymorphicWithoutForge = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                "FreakyKit.Forge.ForgePolymorphicAttribute",
                predicate: static (node, _) => node is MethodDeclarationSyntax,
                transform: static (ctx, ct) => DetectForgePolymorphicWithoutForge(ctx, ct))
            .WithTrackingName(TrackingNames.Validation)
            .Where(static diag => diag is not null)
            .Select(static (diag, _) => diag!);

        context.RegisterSourceOutput(forgePolymorphicWithoutForge, static (spc, diag) =>
        {
            spc.ReportDiagnostic(diag.ToDiagnostic());
        });

        // FKF527/FKF528: [ForgeMap]/[ForgeIgnore] that can't take effect. Which types forge methods map from and
        // to is built once per forge class (equatable), unioned into one index, and each attribute is a lookup —
        // not a scan of every syntax tree per attribute. Unchanged attributes and an unchanged index stay cached.
        var forgeTypeUsage = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                "FreakyKit.Forge.ForgeAttribute",
                predicate: static (node, _) => node is ClassDeclarationSyntax,
                transform: static (ctx, ct) => ExtractForgeTypeUsage(ctx, ct))
            .WithTrackingName(TrackingNames.Validation)
            .Where(static usage => usage is not null)
            .Select(static (usage, _) => usage!)
            .Collect()
            .Select(static (usages, _) => ForgeTypeUsageIndex.Create(usages))
            .WithTrackingName(TrackingNames.TypeUsage);

        var forgeMapWithoutEffect = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                "FreakyKit.Forge.ForgeMapAttribute",
                predicate: static (node, _) => node is PropertyDeclarationSyntax or FieldDeclarationSyntax,
                transform: static (ctx, ct) => ExtractAttributeTarget(ctx, ct))
            .WithTrackingName(TrackingNames.Validation)
            .Where(static target => target is not null)
            .Combine(forgeTypeUsage)
            .Select(static (pair, _) => DetectForgeMapWithoutEffect(pair.Left!, pair.Right))
            .WithTrackingName(TrackingNames.Validation)
            .Where(static diag => diag is not null)
            .Select(static (diag, _) => diag!);

        context.RegisterSourceOutput(forgeMapWithoutEffect, static (spc, diag) =>
        {
            spc.ReportDiagnostic(diag.ToDiagnostic());
        });

        var forgeIgnoreWithoutEffect = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                "FreakyKit.Forge.ForgeIgnoreAttribute",
                predicate: static (node, _) => node is PropertyDeclarationSyntax or FieldDeclarationSyntax,
                transform: static (ctx, ct) => ExtractAttributeTarget(ctx, ct))
            .WithTrackingName(TrackingNames.Validation)
            .Where(static target => target is not null)
            .Combine(forgeTypeUsage)
            .Select(static (pair, _) => DetectForgeIgnoreWithoutEffect(pair.Left!, pair.Right))
            .WithTrackingName(TrackingNames.Validation)
            .Where(static diag => diag is not null)
            .Select(static (diag, _) => diag!);

        context.RegisterSourceOutput(forgeIgnoreWithoutEffect, static (spc, diag) =>
        {
            spc.ReportDiagnostic(diag.ToDiagnostic());
        });
    }

    // ─── Utilities ────────────────────────────────────────────────────────────

    /// <summary>
    /// Safely get a line number from a method's location. Handles null locations and exceptions.
    /// </summary>
    private static int GetSafeLineNumber(IMethodSymbol? method)
    {
        if (method?.Locations.Length == 0) return 0;
        try
        {
            var location = method?.Locations[0];
            if (location == null) return 0;
            return location.GetLineSpan().StartLinePosition.Line + 1;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Safely get the first location from a method. Returns null if unavailable.
    /// </summary>
    private static Location? GetSafeLocation(IMethodSymbol? method)
    {
        return method?.Locations.FirstOrDefault();
    }

    /// <summary>
    /// Build a collection expression with the specified fallback value, avoiding string replacement issues.
    /// Reconstructs the expression from components rather than post-processing with Replace.
    /// </summary>
    private static string BuildCollectionExpressionWithFallback(
        string sourceAccessor,
        string? elementForgeMethod,
        string materializer,
        string fallback)
    {
        string selectPart;
        if (elementForgeMethod != null)
            selectPart = $"{sourceAccessor}.Select({ElementVariable} => {elementForgeMethod}({ElementVariable}))";
        else
            selectPart = sourceAccessor;

        return $"{sourceAccessor} != null ? {selectPart}{materializer} : {fallback}";
    }

    /// <summary>
    /// Validate NullFallback preconditions and emit diagnostics for conflicts.
    /// Returns true if a fatal error (FKF315) was found and assignment should be skipped.
    /// </summary>
    private static bool ValidateNullFallbackConflicts(
        bool memberIgnoreIfNull,
        int nullFallbackInt,
        string destMemberName,
        ITypeSymbol srcType,
        IMethodSymbol method,
        List<DiagnosticInfo> diagnostics)
    {
        // FKF315: Error if both IgnoreIfNull and NullFallback are set
        if (memberIgnoreIfNull && nullFallbackInt != 0)
        {
            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.IgnoreIfNullAndNullFallbackConflict,
                GetSafeLocation(method),
                destMemberName));
            return true;
        }

        // FKF314: Warning if NullFallback on a value type (it can't be null). An unconstrained type parameter of a
        // generic forge method can hold null, so it isn't one.
        if (nullFallbackInt != 0 && srcType.IsValueType)
        {
            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.NullFallbackOnValueType,
                GetSafeLocation(method),
                destMemberName));
        }

        return false;
    }

    // ─── Extraction ───────────────────────────────────────────────────────────

    private static ForgeClassResult ExtractForgeClass(
        GeneratorAttributeSyntaxContext ctx,
        System.Threading.CancellationToken ct)
    {
        var type = ctx.TargetSymbol as INamedTypeSymbol;
        if (type is null) return ForgeClassResult.Empty;

        var diagnostics = new List<DiagnosticInfo>();

        var forgeClassAttr = type.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeAttribute");

        if (forgeClassAttr is null) return ForgeClassResult.Empty;

        var mode = GetForgeMode(forgeClassAttr);
        var includePrivate = GetBoolNamedArg(forgeClassAttr, "ShouldIncludePrivate");
        // Default is true; only false if explicitly set
        var generateExtensionMethods = forgeClassAttr.NamedArguments
            .FirstOrDefault(a => a.Key == "GenerateExtensionMethods").Value.Value is bool val
            ? val
            : true;

        // Collect all candidate static partial methods
        var allMethods = type.GetMembers()
            .OfType<IMethodSymbol>()
            .Where(m => m.IsStatic && m.IsPartialDefinition)
            .ToList();

        var forgeMethods = new List<IMethodSymbol>();
        var overloadCandidates = new Dictionary<string, List<IMethodSymbol>>();

        foreach (var method in allMethods)
        {
            bool hasForgeAttr = HasForgeAttribute(method);
            bool isCandidate = IsForgeMethodShape(method);

            if (!isCandidate && !hasForgeAttr) continue;

            // A hand-written implementation part: never generated (a second body would fail with CS0757).
            // FKF020 (with [ForgeMethod]) / FKF022 (implicit mode) are analyzer-owned, like the other selection
            // diagnostics. Not an overload candidate either.
            if (ForgeMatching.GetHandWrittenImplementation(method) != null) continue;

            // Explicit mode: ignore non-attributed candidates (analyzer handles FKF002)
            if (mode == GeneratorForgeMode.Explicit && !hasForgeAttr) continue;

            // Skip hook/helper methods that match forge shapes but are not intended to be forges
            // (OnBeforeXxx and OnAfterXxx void methods are hooks called by forge methods, not forge methods themselves)
            // Non-void methods like OnAfterSummary are eligible forge methods
            if ((method.Name.StartsWith("OnBefore") || method.Name.StartsWith("OnAfter")) && method.ReturnsVoid)
                continue;

            // Private filter (analyzer handles FKF010)
            if (method.DeclaredAccessibility == Accessibility.Private && !includePrivate) continue;

            // Shape filter — only [ForgeMethod]-attributed methods reach here without a valid shape
            if (!isCandidate)
            {
                // FKF021: [ForgeMethod] on a method the generator cannot implement
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.ForgeMethodInvalidShape,
                    GetSafeLocation(method),
                    method.Name,
                    GetForgeMethodShapeViolation(method) ?? "does not have a valid forge method shape"));
                continue;
            }

            if (!overloadCandidates.TryGetValue(method.Name, out var bucket))
            {
                bucket = new List<IMethodSymbol>();
                overloadCandidates[method.Name] = bucket;
            }
            bucket.Add(method);
        }

        // FKF021: [ForgeMethod] on methods that are not static partial declarations never reach the
        // loop above. Bodied partials are excluded here — they are reported as FKF020 instead.
        foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
        {
            if (method.IsStatic && method.IsPartialDefinition) continue;
            if (!HasForgeAttribute(method)) continue;
            if (IsPartialWithBody(method, ct)) continue;

            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.ForgeMethodInvalidShape,
                GetSafeLocation(method),
                method.Name,
                GetForgeMethodShapeViolation(method) ?? "does not have a valid forge method shape"));
        }

        // FKF030: overload detection
        foreach (var kvp in overloadCandidates)
        {
            if (kvp.Value.Count > 1)
            {
                foreach (var m in kvp.Value)
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.ForgeMethodNameOverloaded,
                        GetSafeLocation(m),
                        kvp.Key,
                        type.Name));
                }
            }
            else
            {
                forgeMethods.Add(kvp.Value[0]);
            }
        }

        // If any errors so far, stop
        bool hasErrors = diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
        if (hasErrors)
            return new ForgeClassResult(null, diagnostics, hasErrors: true);

        // Extract and validate [ForgeUses] early so we can use it during method extraction
        var (includedForgeClasses, forgeUsesDiags) = ExtractAndValidateForgeUses(type, ctx.SemanticModel.Compilation, diagnostics);
        diagnostics.AddRange(forgeUsesDiags);
        var forgeUsesErrors = forgeUsesDiags.Any(d => d.Severity == DiagnosticSeverity.Error);
        if (forgeUsesErrors)
            return new ForgeClassResult(null, diagnostics, hasErrors: true);

        // Extract and validate [ForgeIncludes] early so we can merge profile assignments after method extraction
        var (includedProfileClasses, forgeIncludesDiags) = ExtractAndValidateForgeIncludes(type, ctx.SemanticModel.Compilation, diagnostics);
        diagnostics.AddRange(forgeIncludesDiags);
        var forgeIncludesErrors = forgeIncludesDiags.Any(d => d.Severity == DiagnosticSeverity.Error);
        if (forgeIncludesErrors)
            return new ForgeClassResult(null, diagnostics, hasErrors: true);

        // Types whose short names would be ambiguous in the generated file get qualified names.
        // Cleared in the finally below; nothing after this point may return without it.
        s_qualifiedTypeKeys = ComputeAmbiguousTypeKeys(type, forgeMethods, ctx.SemanticModel.Compilation, ct);
        try
        {
        return ExtractForgeClassModels(ctx, ct, type, diagnostics, forgeMethods, includedForgeClasses, includedProfileClasses, generateExtensionMethods);
        }
        finally
        {
            s_qualifiedTypeKeys = null;
        }
    }

    private static ForgeClassResult ExtractForgeClassModels(
        GeneratorAttributeSyntaxContext ctx,
        System.Threading.CancellationToken ct,
        INamedTypeSymbol type,
        List<DiagnosticInfo> diagnostics,
        List<IMethodSymbol> forgeMethods,
        IReadOnlyList<string> includedForgeClasses,
        IReadOnlyList<string> includedProfileClasses,
        bool generateExtensionMethods)
    {
        bool hasErrors = false;

        // Extract each forge method model, keeping paired with its IMethodSymbol
        var methodModels = new List<ForgeMethodModel>();
        var methodSymbols = new List<IMethodSymbol>();
        foreach (var method in forgeMethods)
        {
            var (methodModel, methodDiags) = ExtractForgeMethod(method, type, ctx.SemanticModel.Compilation, ct, includedForgeClasses, includedProfileClasses);
            diagnostics.AddRange(methodDiags);

            if (methodDiags.Any(d => d.Severity == DiagnosticSeverity.Error))
            {
                hasErrors = true;
                // Collect all method errors before stopping
            }
            else if (methodModel != null)
            {
                methodModels.Add(methodModel);
                methodSymbols.Add(method);
            }
        }

        if (hasErrors)
            return new ForgeClassResult(null, diagnostics, hasErrors: true);

        // Merge included profile assignments into each method (ForgeIncludes)
        if (includedProfileClasses.Count > 0)
        {
            // Cache profile method extraction results across consuming methods to avoid re-extraction
            var profileMethodCache = new Dictionary<string, ForgeMethodModel?>();
            // Track which profiles had at least one compatible method across ALL consuming methods
            var allCompatibleProfiles = new HashSet<string>();

            var mergedMethodModels = new List<ForgeMethodModel>();
            for (int i = 0; i < methodModels.Count; i++)
            {
                var mm = methodModels[i];
                var originalMethod = methodSymbols[i];

                // Only merge for Create/Update methods (not collection/dictionary projections or polymorphic dispatch)
                if (mm.MethodKind == ForgeMethodKind.Create || mm.MethodKind == ForgeMethodKind.Update)
                {
                    var (mergedAssignments, mergeDiags, compatibleProfiles, inheritedMapperCalls) = MergeIncludedProfileAssignments(
                        originalMethod, type, includedProfileClasses,
                        new List<MemberAssignmentModel>(mm.Assignments),
                        ctx.SemanticModel.Compilation, ct,
                        mm.Construction,
                        profileMethodCache);
                    diagnostics.AddRange(mergeDiags);
                    foreach (var p in compatibleProfiles)
                        allCompatibleProfiles.Add(p);
                    // FKF546 was reported before the merge: a mapper only inherited assignments call is used after all
                    if (inheritedMapperCalls.Count > 0)
                        diagnostics.RemoveAll(d => d.Id == ForgeDiagnostics.MapperParameterUnused.Id &&
                                                   d.MessageArgs[1] == originalMethod.Name &&
                                                   inheritedMapperCalls.Contains(d.MessageArgs[0]));

                    if (mergedAssignments.Count != mm.Assignments.Count ||
                        !mergedAssignments.SequenceEqual(mm.Assignments))
                    {
                        // Rebuild method model with merged assignments
                        mm = mm.WithAssignments(mergedAssignments);
                    }
                }
                mergedMethodModels.Add(mm);
            }
            methodModels = mergedMethodModels;

            // FKF536: emit once per included profile class that had no compatible method
            // across ANY consuming method in this forge class
            foreach (var profileFqn in includedProfileClasses)
            {
                if (!allCompatibleProfiles.Contains(profileFqn))
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.IncludesNoCompatibleMethod,
                        type.Locations.FirstOrDefault(),
                        profileFqn,
                        type.Name));
                }
            }
        }

        // Detect circular nested forge before expression inlining
        DetectCircularNestedForge(methodModels, methodSymbols, diagnostics);
        var circularErrors = diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error && d.Id == "FKF301");
        if (circularErrors)
            return new ForgeClassResult(null, diagnostics, hasErrors: true);

        // Phase 5 (expression projections): resolve nested-forge inlining.
        // Walks each GenerateExpression method's assignments and replaces nested-forge markers
        // with inlined expression bodies. Detects cycles (FKF507) and emits info for deep nesting (FKF508).
        var methodLocations = new Dictionary<string, Location?>();
        for (int i = 0; i < methodModels.Count && i < methodSymbols.Count; i++)
            methodLocations[methodModels[i].MethodName] = GetSafeLocation(methodSymbols[i]);
        ResolveExpressionInlining(methodModels, diagnostics, ct, methodLocations);
        ReportSkippedExpressionProperties(methodModels, methodSymbols, diagnostics);
        var inliningErrors = diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error && d.Id == "FKF507");
        if (inliningErrors)
            return new ForgeClassResult(null, diagnostics, hasErrors: true);

        var ns = type.ContainingNamespace?.IsGlobalNamespace == true
            ? string.Empty
            : type.ContainingNamespace?.ToDisplayString() ?? string.Empty;

        var classAccessibility = AccessibilityToString(type.DeclaredAccessibility);

        // Build containing type chain (outermost first) for nested classes
        var containingTypes = BuildContainingTypeChain(type);

        var classModel = new ForgeClassModel(
            @namespace: ns,
            className: type.Name,
            accessibility: classAccessibility,
            fullyQualifiedName: type.ToDisplayString(),
            hasErrors: false,
            methods: methodModels,
            containingTypes: containingTypes,
            generateExtensionMethods: generateExtensionMethods,
            includedForgeClasses: includedForgeClasses,
            includedProfileClasses: includedProfileClasses,
            fileUsings: CollectFileUsings(type, methodSymbols, ns, ct),
            namespaceUsings: CollectNamespaceUsings(type, ct));

        return new ForgeClassResult(classModel, diagnostics, hasErrors: false);
    }

    /// <summary>
    /// Extracts and validates a single forge method, building its model for code generation.
    /// Pipeline: shape detection → member discovery → constructor selection → assignment extraction
    /// → expression property generation → validation. Emits diagnostics for shape violations, member
    /// conflicts, and type mismatches. Returns null model on critical errors; diagnostics are always populated.
    /// </summary>
    // Names of the temporaries generated code declares for the method being extracted (a Select lambda's element,
    // a dictionary entry): "x" and "__kvp" unless a parameter of the method has that name. Thread-static because
    // extraction is synchronous per forge class and a profile method is extracted inside its consuming method.
    [ThreadStatic] private static string? t_elementVariable;
    [ThreadStatic] private static string? t_entryVariable;
    private static string ElementVariable => t_elementVariable ?? "x";
    private static string EntryVariable => t_entryVariable ?? "__kvp";

    /// <summary><paramref name="preferred"/>, or a numbered variant of it no parameter is named (parameter names may carry an <c>@</c>).</summary>
    internal static string TemporaryName(string preferred, IEnumerable<string> parameterNames)
    {
        var taken = new HashSet<string>(parameterNames.Select(n => n.TrimStart('@')));
        var name = preferred;
        for (int i = 1; taken.Contains(name); i++)
            name = $"__{preferred.TrimStart('_')}{i}";
        return name;
    }

    private static (ForgeMethodModel? Model, List<DiagnosticInfo> Diagnostics) ExtractForgeMethod(
        IMethodSymbol method,
        INamedTypeSymbol forgeClass,
        Microsoft.CodeAnalysis.Compilation compilation,
        System.Threading.CancellationToken ct,
        IReadOnlyList<string>? includedForgeClasses = null,
        IReadOnlyList<string>? includedProfileClasses = null)
    {
        var (previousElement, previousEntry) = (t_elementVariable, t_entryVariable);
        var parameterNames = method.Parameters.Select(p => p.Name).ToList();
        t_elementVariable = TemporaryName("x", parameterNames);
        t_entryVariable = TemporaryName("__kvp", parameterNames);
        try
        {
            return ExtractForgeMethodWithMappers(method, forgeClass, compilation, ct, includedForgeClasses, includedProfileClasses);
        }
        finally
        {
            (t_elementVariable, t_entryVariable) = (previousElement, previousEntry);
        }
    }

    private static (ForgeMethodModel? Model, List<DiagnosticInfo> Diagnostics) ExtractForgeMethodWithMappers(
        IMethodSymbol method,
        INamedTypeSymbol forgeClass,
        Microsoft.CodeAnalysis.Compilation compilation,
        System.Threading.CancellationToken ct,
        IReadOnlyList<string>? includedForgeClasses,
        IReadOnlyList<string>? includedProfileClasses)
    {
        // Generic forge methods: the mapper parameters (Func<TIn, TOut>) map whatever only they can map
        var mappers = ForgeMatching.GetMappers(method);
        var usedMappers = new HashSet<string>();
        var (model, diagnostics) = ExtractForgeMethodCore(method, forgeClass, compilation, ct,
            includedForgeClasses, includedProfileClasses, mappers, usedMappers);

        if (model == null || method.TypeParameters.Length == 0 ||
            diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
            return (model, diagnostics);

        // FKF546: a mapper nothing calls
        foreach (var mapper in mappers)
        {
            if (usedMappers.Contains(mapper.Name)) continue;
            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.MapperParameterUnused,
                GetSafeLocation(method),
                mapper.Name,
                method.Name,
                mapper.From.ToDisplayString(),
                mapper.To.ToDisplayString()));
        }

        var signature = BuildGenericSignature(method);
        return (model.WithGenericSignature(signature.TypeParameters, signature.ExtraParameters,
            signature.ExtraArguments, signature.Constraints), diagnostics);
    }

    private static (ForgeMethodModel? Model, List<DiagnosticInfo> Diagnostics) ExtractForgeMethodCore(
        IMethodSymbol method,
        INamedTypeSymbol forgeClass,
        Microsoft.CodeAnalysis.Compilation compilation,
        System.Threading.CancellationToken ct,
        IReadOnlyList<string>? includedForgeClasses,
        IReadOnlyList<string>? includedProfileClasses,
        IReadOnlyList<TypeMapper> mappers,
        HashSet<string> usedMappers)
    {
        var diagnostics = new List<DiagnosticInfo>();

        // Detect update vs create shape
        bool isUpdate = IsUpdateMethodShape(method);
        var methodKind = isUpdate ? ForgeMethodKind.Update : ForgeMethodKind.Create;

        var srcParamName = ForgeMatching.EscapeIdentifier(method.Parameters[0].Name);

        // FKF545: what generic forge methods can't do
        if (method.TypeParameters.Length > 0)
        {
            string? unsupported = null;
            if (method.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgePolymorphicAttribute"))
                unsupported = "can't be a polymorphic dispatch method ([ForgePolymorphic])";
            else if (GetForgeAttribute(method) is AttributeData genericForgeAttr && GetBoolNamedArg(genericForgeAttr, "GenerateExpression"))
                unsupported = "can't generate an expression property (GenerateExpression = true): an Expression<Func<,>> property can't be generic";
            else if (GetDictionaryKeyValueTypes(method.Parameters[0].Type, out _, out _) !=
                     GetDictionaryKeyValueTypes(method.ReturnsVoid ? method.Parameters[1].Type : method.ReturnType, out _, out _))
                unsupported = "can't convert between a dictionary and an object";
            if (unsupported != null)
            {
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.GenericForgeMethodUnsupported,
                    GetSafeLocation(method),
                    method.Name,
                    unsupported));
                return (null, diagnostics);
            }
        }

        // ── Polymorphic dispatch detection ───────────────────────────────────
        var polymorphicAttrs = method.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgePolymorphicAttribute")
            .ToList();

        if (polymorphicAttrs.Count > 0)
        {
            if (isUpdate)
            {
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.PolymorphicIncompatibleOptions,
                    GetSafeLocation(method),
                    method.Name,
                    "update method shape (void return, two parameters)"));
                return (null, diagnostics);
            }
            return ExtractPolymorphicDispatchMethod(method, forgeClass, polymorphicAttrs, srcParamName, diagnostics, compilation, includedForgeClasses);
        }

        // ── Dictionary projection detection ───────────────────────────────────
        if (!isUpdate)
        {
            var rawSrc = method.Parameters[0].Type;
            var rawDest = method.ReturnType;
            if (GetDictionaryKeyValueTypes(rawSrc, out var srcDictKey, out var srcDictVal) &&
                GetDictionaryKeyValueTypes(rawDest, out var destDictKey, out var destDictVal))
            {
                return ExtractDictionaryProjectMethod(method, forgeClass, rawSrc, rawDest,
                    srcDictKey!, srcDictVal!, destDictKey!, destDictVal!, srcParamName, diagnostics, compilation, includedForgeClasses,
                    mappers, usedMappers);
            }
        }

        // ── Collection projection detection (before INamedTypeSymbol cast) ────
        // Handles both INamedTypeSymbol (List<T>) and IArrayTypeSymbol (T[]) source/dest.
        if (!isUpdate)
        {
            var rawSrc = method.Parameters[0].Type;
            var rawDest = method.ReturnType;
            var srcElemType = GetCollectionElementType(rawSrc);
            var destElemType = GetCollectionElementType(rawDest);
            if (srcElemType != null && destElemType != null)
            {
                return ExtractCollectionProjectMethod(method, forgeClass, rawSrc, rawDest,
                    srcElemType, destElemType, srcParamName, diagnostics, compilation, includedForgeClasses,
                    mappers, usedMappers);
            }
        }

        // ── Dictionary mapping detection (dict ↔ object) ────────────────────────
        if (!isUpdate)
        {
            var rawSrc = method.Parameters[0].Type;
            var rawDest = method.ReturnType;
            bool srcIsDict = GetDictionaryKeyValueTypes(rawSrc, out var srcDictKey, out var srcDictVal);
            bool destIsDict = GetDictionaryKeyValueTypes(rawDest, out var destDictKey, out var destDictVal);

            // Dict → Object
            if (srcIsDict && !destIsDict && rawDest is INamedTypeSymbol destObj)
            {
                if (srcDictKey?.ToDisplayString() != "string")
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.DictionaryKeyTypeNotString,
                        GetSafeLocation(method),
                        rawSrc.ToDisplayString(), srcDictKey?.ToDisplayString() ?? "unknown"));
                    return (null, diagnostics);
                }
                return ExtractDictionaryToObjectMethod(method, forgeClass, rawSrc, destObj,
                    srcDictVal!, srcParamName, diagnostics, compilation, includedForgeClasses);
            }

            // Object → Dict
            if (!srcIsDict && destIsDict && rawSrc is INamedTypeSymbol srcObj)
            {
                if (destDictKey?.ToDisplayString() != "string")
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.DictionaryKeyTypeNotString,
                        GetSafeLocation(method),
                        rawDest.ToDisplayString(), destDictKey?.ToDisplayString() ?? "unknown"));
                    return (null, diagnostics);
                }
                return ExtractObjectToDictionaryMethod(method, forgeClass, srcObj, rawDest,
                    destDictVal!, srcParamName, diagnostics, compilation, includedForgeClasses);
            }
        }

        INamedTypeSymbol? sourceType;
        INamedTypeSymbol? destType;
        string destParameterName;

        if (isUpdate)
        {
            sourceType = method.Parameters[0].Type as INamedTypeSymbol;
            destType = method.Parameters[1].Type as INamedTypeSymbol;
            destParameterName = ForgeMatching.EscapeIdentifier(method.Parameters[1].Name);

            // FKF040: info about update mode
            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.UpdateModeActivated,
                GetSafeLocation(method),
                method.Name));
        }
        else
        {
            sourceType = method.Parameters[0].Type as INamedTypeSymbol;
            destType = method.ReturnType as INamedTypeSymbol;
            destParameterName = "";
        }

        // FKF204: source/destination is not a named type (array ↔ object, type parameter, pointer, dynamic)
        if (sourceType is null)
        {
            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.UnsupportedForgeMethodType,
                GetSafeLocation(method),
                method.Name,
                "source",
                method.Parameters[0].Type.ToDisplayString()));
        }
        if (destType is null)
        {
            var rawDestType = isUpdate ? method.Parameters[1].Type : method.ReturnType;
            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.UnsupportedForgeMethodType,
                GetSafeLocation(method),
                method.Name,
                "destination",
                rawDestType.ToDisplayString()));
        }
        if (sourceType is null || destType is null)
            return (null, diagnostics);

        var forgeAttr = GetForgeAttribute(method);
        bool includeFields = forgeAttr != null && GetBoolNamedArg(forgeAttr, "ShouldIncludeFields");
        bool allowNested = forgeAttr != null && GetBoolNamedArg(forgeAttr, "AllowNestedForging");
        bool allowFlattening = forgeAttr != null && GetBoolNamedArg(forgeAttr, "AllowFlattening");
        bool methodIgnoreIfNull = forgeAttr != null && GetForgePolicyAsBoolean(forgeAttr, "IgnoreIfNull");
        bool generateExpression = forgeAttr != null && GetBoolNamedArg(forgeAttr, "GenerateExpression");
        bool methodShareReference = forgeAttr != null && GetForgePolicyAsBoolean(forgeAttr, "ShareReference");
        int enumMappingStrategy = GetEnumMappingStrategy(forgeAttr);

        // FKF504: GenerateExpression is incompatible with update method shape
        if (generateExpression && isUpdate)
        {
            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.ExpressionIncompatibleWithUpdate,
                GetSafeLocation(method),
                method.Name));
            generateExpression = false;
        }

        if (includeFields)
        {
            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.FieldsEnabled,
                GetSafeLocation(method),
                method.Name));
        }

        // Collect source members
        var forgeAssembly = forgeClass.ContainingAssembly;
        var inaccessibleSourceMembers = new List<InaccessibleMember>();
        var sourceMembers = CollectMembers(sourceType, includeFields, method, diagnostics, isSourceSide: true, forgeAssembly: forgeAssembly, inaccessible: inaccessibleSourceMembers);

        // Collect dest members (no FKF400 for dest — only source triggers it)
        var inaccessibleDestMembers = new List<InaccessibleMember>();
        var destMembers = CollectMembers(destType, includeFields, null, null, isSourceSide: false, forgeAssembly: forgeAssembly, inaccessible: inaccessibleDestMembers);

        // FKF113: source member has a destination counterpart but cannot be read
        var reportedInaccessible = new HashSet<string>();
        foreach (var skipped in inaccessibleSourceMembers)
        {
            if (sourceMembers.ContainsKey(skipped.Key)) continue;   // an accessible member with this key wins
            if (!destMembers.ContainsKey(skipped.Key)) continue;    // no counterpart — nothing was lost
            if (IsReadOnlyMember(destType, skipped.Key, forgeAssembly)) continue; // counterpart can't be set anyway
            if (!reportedInaccessible.Add("s:" + skipped.Key)) continue;
            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.MemberNotAccessible,
                GetSafeLocation(method),
                skipped.Name,
                sourceType.Name,
                skipped.Reason));
        }

        // Determine construction (skip for update methods)
        ConstructionModel construction;
        if (isUpdate)
        {
            construction = new ConstructionModel(ConstructionKind.None, new List<ConstructorArgModel>());

            // FKF041: check that dest type has at least one settable member
            // (init-only members can't be assigned in an update method)
            bool hasSettable = false;
            foreach (var kvp in destMembers)
            {
                if (!IsReadOnlyMember(destType, kvp.Key, forgeAssembly) && !IsInitOnlyMember(destType, kvp.Key, forgeAssembly))
                {
                    hasSettable = true;
                    break;
                }
            }
            if (!hasSettable)
            {
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.UpdateDestinationNoSettableMembers,
                    GetSafeLocation(method),
                    method.Name,
                    destType.Name));
                return (null, diagnostics);
            }
        }
        else
        {
            var (ctorConstruction, ctorDiags) = DetermineConstruction(destType, sourceMembers, method, srcParamName, sourceType, mappers, usedMappers);
            construction = ctorConstruction;
            diagnostics.AddRange(ctorDiags);

            if (ctorDiags.Any(d => d.Severity == DiagnosticSeverity.Error))
                return (null, diagnostics);
        }

        // Determine member assignments
        var assignments = new List<MemberAssignmentModel>();
        var matchedSourceKeys = new HashSet<string>();
        bool hasTypeMismatch = false;

        // Members used in constructor args should not be reassigned
        var constructorUsedKeys = new HashSet<string>(
            construction.ConstructorArgs.Select(a => a.ParameterName.ToLowerInvariant()));

        // FKF113: destination member has a source counterpart but cannot be written
        // (unless a constructor parameter already provides it)
        foreach (var skipped in inaccessibleDestMembers)
        {
            if (destMembers.ContainsKey(skipped.Key)) continue;
            if (!sourceMembers.ContainsKey(skipped.Key)) continue;
            if (constructorUsedKeys.Contains(skipped.Key) && construction.Kind == ConstructionKind.Parameterized) continue;
            if (!reportedInaccessible.Add("d:" + skipped.Key)) continue;
            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.MemberNotAccessible,
                GetSafeLocation(method),
                skipped.Name,
                destType.Name,
                skipped.Reason));
        }

        // One shared decision per destination member (the analyzer reads the same decisions)
        var matchOptions = new MatchOptions(includeFields, allowNested, allowFlattening, isUpdate);
        var forgeUsesClassSymbols = ResolveForgeClassesByName(compilation, includedForgeClasses);
        var boundKeys = construction.Kind == ConstructionKind.Parameterized
            ? (ICollection<string>)constructorUsedKeys
            : Array.Empty<string>();
        // Members a [ForgeIncludes] profile assigns: when this method can't map one itself, the merged profile
        // assignment covers it, so it is neither an error (FKF200) nor skipped
        var profileAssignments = includedProfileClasses is { Count: > 0 }
            ? ForgeMatching.CollectProfileAssignments(ResolveForgeClassesByName(compilation, includedProfileClasses),
                sourceType, destType, boundKeys, isUpdate, compilation, mappers)
            : null;

        foreach (var destKvp in destMembers)
        {
            var key = destKvp.Key;
            var destMember = destKvp.Value;

            var decision = ForgeMatching.DecideMember(destMember, sourceType, destType, sourceMembers, boundKeys,
                matchOptions, forgeClass, forgeUsesClassSymbols, compilation, srcParamName, mappers);

            // Set through the constructor, or can't be assigned here (FKF107 from the analyzer)
            if (decision.Kind is MemberDecisionKind.ConstructorBound or MemberDecisionKind.ReadOnly or MemberDecisionKind.InitOnlyInUpdate)
                continue;

            if (decision.Kind == MemberDecisionKind.Matched && !decision.Pair!.Maps &&
                profileAssignments != null && profileAssignments.AssignedDestNames.Contains(destMember.Name))
                continue;

            bool initOnly = decision.IsInitOnly;

            if (decision.Kind == MemberDecisionKind.Flattened)
            {
                // Flattening: dest "AddressCity" → source "Address.City"
                var flat = decision.Flattening!;
                var flattenExpr = flat.Expression;
                var flatteningDepth = flat.Depth;
                var flatteningPath = flat.Path;
                var ambiguousFlattening = flat.Ambiguous;

                // FKF530: more than one flattened path resolved; report the one that was selected
                if (ambiguousFlattening)
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.AmbiguousFlatteningAutoResolved,
                        GetSafeLocation(method),
                        destMember.Name,
                        key,
                        flatteningPath ?? "unknown"));
                }
                else
                {
                    // FKF106 only when the mapping is actually generated (FKF530 is an error)
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.FlattenedMapping,
                        GetSafeLocation(method),
                        destMember.Name,
                        sourceType.Name,
                        flattenExpr.Replace($"{srcParamName}.", "")));
                }

                // FKF531: Emit info diagnostic if flattening depth >= threshold
                if (flatteningDepth >= FlatteningDiagnosticThreshold)
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.DeepFlatteningDetected,
                        GetSafeLocation(method),
                        destMember.Name,
                        flatteningDepth,   // levels of navigation: Address.Coords.Point.Code = 3
                        flatteningPath ?? flattenExpr.Replace($"{srcParamName}.", "")));
                }

                // A `?.` chain ending in a non-nullable value type yields Nullable<T>; coalesce it back to
                // T for a non-nullable value-type destination. Reference-type destinations take the chain
                // as-is (coalescing a reference to `default` is a no-op).
                bool valueTypeDest = destMember.Type.IsValueType
                    && destMember.Type.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T;
                string finalFlattenExpr = flattenExpr;
                if (flattenExpr.Contains("?.") && valueTypeDest)
                    finalFlattenExpr = $"({flattenExpr}) ?? default";

                // Expression-tree form: `?.` isn't allowed in expression-tree lambdas, so guard each
                // nullable hop with a ternary and read the leaf through plain `.` access:
                //   source.A?.B?.Count  →  source.A == null ? D : source.A.B == null ? D : source.A.B.Count
                // D is the destination's default for a value-type destination (the leaf is already T, so
                // no `??`), otherwise null. (No `?? default` on references — it was a no-op that EF turned
                // into COALESCE(x, NULL).) Only branches that bypass the leaf return D, so every arm has
                // the destination's type. Value-type intermediates have no `?.` and need no guard.
                string exprFlatten = flattenExpr;
                var hops = flattenExpr.Split(new[] { "?." }, StringSplitOptions.None);
                if (hops.Length > 1)
                {
                    string nullArm = valueTypeDest
                        ? $"default({BuildShortTypeName(destMember.Type)})"
                        : "null";
                    var guarded = new StringBuilder();
                    string receiver = hops[0];
                    for (int i = 0; i < hops.Length - 1; i++)
                    {
                        if (i > 0)
                            receiver += "." + hops[i];
                        guarded.Append($"{receiver} == null ? {nullArm} : ");
                    }
                    guarded.Append(string.Join(".", hops));
                    exprFlatten = guarded.ToString();
                }

                assignments.Add(new MemberAssignmentModel(
                    destMemberName: destMember.Name,
                    sourceExpression: finalFlattenExpr,
                    isInitOnly: initOnly,
                    expressionAssignment: exprFlatten));
                continue;
            }

            if (decision.Kind == MemberDecisionKind.Unmatched)
            {
                var flat = decision.Flattening;

                // FKF532: Flattening depth limit exceeded
                if (flat != null && flat.DepthExceeded)
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.FlatteningDepthLimitExceeded,
                        GetSafeLocation(method),
                        destMember.Name));
                }

                // FKF544: a flattened path matched by name but not by type
                if (flat?.TypeMismatchPath != null && flat.TypeMismatchType != null)
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.FlatteningTypeMismatch,
                        GetSafeLocation(method),
                        destMember.Name,
                        flat.TypeMismatchPath,
                        flat.TypeMismatchType.ToDisplayString(),
                        destMember.Type.ToDisplayString()));
                }

                // FKF100: reported by the analyzer — the generator just skips
                continue;
            }

            var srcMember = decision.Source!;
            var pair = decision.Pair!;
            matchedSourceKeys.Add(key);

            // Determine IgnoreIfNull: per-member overrides method-level.
            // Precedence: dest-side explicit > src-side explicit > method-level > default (false)
            // The collected symbols, which may be declared on a base type.
            ISymbol? srcSymbolForNull = srcMember.Symbol;
            ISymbol? destSymbolForNull = destMember.Symbol;
            bool? memberIgnoreIfNullExplicit = destSymbolForNull != null ? GetForgeIgnoreIfNull(destSymbolForNull) : null;
            if (memberIgnoreIfNullExplicit == null && srcSymbolForNull != null)
                memberIgnoreIfNullExplicit = GetForgeIgnoreIfNull(srcSymbolForNull);
            bool memberIgnoreIfNull = memberIgnoreIfNullExplicit ?? methodIgnoreIfNull;
            string? nullCheckExpr = memberIgnoreIfNull ? $"{srcParamName}.{srcMember.Name}" : null;

            // Determine IgnoreIfDefault and Condition
            bool memberIgnoreIfDefault = (srcSymbolForNull != null && GetForgeIgnoreIfDefault(srcSymbolForNull))
                || (destSymbolForNull != null && GetForgeIgnoreIfDefault(destSymbolForNull));
            string? conditionMethodName = GetForgeConditionMethod(srcSymbolForNull) ?? GetForgeConditionMethod(destSymbolForNull);
            string? conditionArgumentType = null;

            // Validate condition method if specified
            if (conditionMethodName != null)
            {
                var conditionMethod = ResolveConditionMethod(
                    forgeClass, conditionMethodName, compilation, ConditionLookupClasses(includedForgeClasses, includedProfileClasses),
                    sourceType, out var qualifiedConditionMethodName, out var shadowedBy);

                if (shadowedBy != null)
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.ShadowedConditionMethod,
                        GetSafeLocation(method),
                        destMember.Name,
                        conditionMethodName,
                        qualifiedConditionMethodName ?? conditionMethodName,
                        shadowedBy));
                }

                if (conditionMethod == null)
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.ConditionMethodNotFound,
                        GetSafeLocation(method),
                        destMember.Name,
                        conditionMethodName));
                    conditionMethodName = null;
                }
                else if (!conditionMethod.IsStatic || conditionMethod.Parameters.Length != 1 || !ConditionParameterAcceptsSource(conditionMethod.Parameters[0].Type, sourceType, compilation) || conditionMethod.ReturnType.ToDisplayString() != "bool")
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.InvalidConditionMethodSignature,
                        GetSafeLocation(method),
                        destMember.Name,
                        conditionMethodName));
                    conditionMethodName = null;
                }
                else if (conditionMethod.DeclaredAccessibility != Accessibility.Public && conditionMethod.DeclaredAccessibility != Accessibility.Internal)
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.ConditionMethodNotAccessible,
                        GetSafeLocation(method),
                        destMember.Name,
                        conditionMethodName));
                    conditionMethodName = null;
                }
                else
                {
                    conditionMethodName = qualifiedConditionMethodName;
                    // With overloads, the call passes the source as the validated overload's parameter type, so overload
                    // resolution can't pick another one (a more specific one with another return type, or an ambiguous pair)
                    if (TypeIdentity(conditionMethod.Parameters[0].Type) != TypeIdentity(sourceType) &&
                        conditionMethod.ContainingType.GetMembers(conditionMethod.Name).OfType<IMethodSymbol>().Count() > 1)
                        conditionArgumentType = conditionMethod.Parameters[0].Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                }
            }

            // Init-only (and required) members can only be set inside the constructor's object
            // initializer — there's no way to wrap that in a runtime `if`. Rather than silently
            // dropping the member (IgnoreIfNull) or silently ignoring the guard (IgnoreIfDefault/
            // Condition), emit FKF316 and fall back to a plain, unconditional assignment.
            if (initOnly)
            {
                if (memberIgnoreIfNull)
                {
                    diagnostics.Add(DiagnosticInfo.Create(ForgeDiagnostics.GuardOnInitOnlyMember, GetSafeLocation(method), destMember.Name, "IgnoreIfNull"));
                    memberIgnoreIfNull = false;
                    nullCheckExpr = null;
                }
                if (memberIgnoreIfDefault)
                {
                    diagnostics.Add(DiagnosticInfo.Create(ForgeDiagnostics.GuardOnInitOnlyMember, GetSafeLocation(method), destMember.Name, "IgnoreIfDefault"));
                    memberIgnoreIfDefault = false;
                }
                if (conditionMethodName != null)
                {
                    diagnostics.Add(DiagnosticInfo.Create(ForgeDiagnostics.GuardOnInitOnlyMember, GetSafeLocation(method), destMember.Name, "Condition"));
                    conditionMethodName = null;
                }
            }

            // IgnoreIfDefault and Condition have no expression-tree equivalent (same as IgnoreIfNull):
            // an EF Core .Select() projection can't express a runtime guard around a member assignment.
            // Members using either are excluded from the generated expression and FKF506 is emitted so
            // the divergence between the imperative method and the expression property is never silent.
            bool excludeFromExpression = memberIgnoreIfNull || memberIgnoreIfDefault || conditionMethodName != null;
            if (generateExpression && excludeFromExpression)
            {
                var reason = conditionMethodName != null
                    ? "Condition has no equivalent in expression trees"
                    : memberIgnoreIfDefault
                        ? "IgnoreIfDefault has no equivalent in expression trees"
                        : "IgnoreIfNull has no equivalent in expression trees";
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.ExpressionMemberExcluded,
                    GetSafeLocation(method),
                    destMember.Name,
                    reason));
            }

            if (pair.Strategy == PairStrategy.SameType)
            {
                // Same type (nullable reference annotations ignored). By default same-type members are direct reference assignments,
                // EXCEPT mutable same-type collections which deep-copy by default (so DTO and source
                // own independent collection instances). The ShareReference flag flips that back.

                // Resolve ShareReference precedence: dest-side > source-side > method-level > default(false).
                // When both source and dest are explicitly set with conflicting values, the dest wins
                // and FKF313 is emitted.
                var srcShareRef = GetForgeMapShareReference(srcSymbolForNull);
                var destShareRef = GetForgeMapShareReference(destSymbolForNull);

                if (srcShareRef.HasValue && destShareRef.HasValue && srcShareRef.Value != destShareRef.Value)
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.ShareReferenceConflict,
                        GetSafeLocation(method),
                        destMember.Name,
                        srcShareRef.Value ? "true" : "false",
                        destShareRef.Value ? "true" : "false"));
                }

                // Effective ShareReference: per-member (dest > src) wins; otherwise method-level.
                bool effectiveShareReference = destShareRef ?? srcShareRef ?? methodShareReference;

                bool isMutableCollection = IsMutableSameTypeCollection(srcMember.Type);
                bool sourceIsRefType = srcMember.Type.IsReferenceType;

                string srcAccessor = $"{srcParamName}.{srcMember.Name}";
                string sourceExpr;
                string? exprAssign;

                if (isMutableCollection && !effectiveShareReference && !memberIgnoreIfNull)
                {
                    // Default for mutable collections: deep-copy via constructor (or .ToArray() for arrays)
                    var copyExpr = BuildSameTypeCollectionCopyExpression(srcMember.Type, srcAccessor);
                    sourceExpr = sourceIsRefType
                        ? $"{srcAccessor} != null ? {copyExpr} : null"
                        : copyExpr;
                    // Expression mode: the same expression is translatable, unless excluded (Condition/IgnoreIfDefault)
                    exprAssign = excludeFromExpression ? null : sourceExpr;
                }
                else
                {
                    // Reference share (or value type, or IgnoreIfNull) — direct assignment
                    sourceExpr = srcAccessor;

                    // FKF311: warn when a mutable same-type collection is reference-shared
                    if (isMutableCollection && effectiveShareReference)
                    {
                        diagnostics.Add(DiagnosticInfo.Create(
                            ForgeDiagnostics.SameTypeCollectionShared,
                            GetSafeLocation(method),
                            destMember.Name));
                    }
                    // FKF312: warn when a same-type mutable reference type (custom class, not collection)
                    // is reference-shared. Always emitted regardless of flag — there's no way to deep-copy
                    // custom classes via Forge today (that's what AllowNestedForging + distinct DTO types is for).
                    else if (!isMutableCollection
                        && sourceIsRefType
                        && srcMember.Type.SpecialType != SpecialType.System_String
                        && srcMember.Type.TypeKind != TypeKind.Enum
                        && !IsImmutableArrayType(srcMember.Type)
                        && !IsImmutableListType(srcMember.Type)
                        && !IsImmutableHashSetType(srcMember.Type))
                    {
                        diagnostics.Add(DiagnosticInfo.Create(
                            ForgeDiagnostics.SameTypeReferenceShared,
                            GetSafeLocation(method),
                            destMember.Name,
                            srcMember.Type.ToDisplayString()));
                    }

                    exprAssign = excludeFromExpression ? null : srcAccessor;
                }

                assignments.Add(new MemberAssignmentModel(
                    destMemberName: destMember.Name,
                    sourceExpression: sourceExpr,
                    ignoreIfNull: memberIgnoreIfNull,
                    nullCheckExpression: nullCheckExpr,
                    isInitOnly: initOnly,
                    expressionAssignment: exprAssign,
                    ignoreIfDefault: memberIgnoreIfDefault,
                    conditionMethodName: conditionMethodName,
                    conditionArgumentType: conditionArgumentType,
                    sourceMemberName: srcMember.Name,
                    sourceMemberType: srcMember.Type.ToDisplayString()));
            }
            else if (pair.Strategy == PairStrategy.Nullable)
            {
                var nullableKind = pair.NullableUnwrap ? NullableConversionKind.UnwrapValue : NullableConversionKind.Direct;
                // Nullable-compatible types
                var paramName = srcParamName;
                var srcSymbol = srcSymbolForNull;
                var destSymbol = destSymbolForNull;
                var defaultValue = (srcSymbol != null ? GetForgeDefaultValue(srcSymbol) : null)
                    ?? (destSymbol != null ? GetForgeDefaultValue(destSymbol) : null);

                string sourceExpr;
                string expressionExpr;
                if (nullableKind == NullableConversionKind.UnwrapValue && defaultValue != null)
                {
                    // Use ?? defaultValue for safe fallback (works in both imperative and expression trees)
                    var literal = defaultValue;
                    sourceExpr = $"{paramName}.{srcMember.Name} ?? {literal}";
                    expressionExpr = $"{paramName}.{srcMember.Name} ?? {literal}";
                }
                else if (nullableKind == NullableConversionKind.UnwrapValue)
                {
                    sourceExpr = $"{paramName}.{srcMember.Name}.Value";
                    // Expression-tree mode: prefer GetValueOrDefault() over .Value to avoid
                    // InvalidOperationException at runtime if the expression is .Compile()'d
                    // and invoked against a null source. EF Core translates both identically.
                    expressionExpr = $"{paramName}.{srcMember.Name}.GetValueOrDefault()";
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.NullableValueTypeMapping,
                        GetSafeLocation(method),
                        key,
                        srcMember.Type.ToDisplayString(),
                        destMember.Type.ToDisplayString()));
                }
                else
                {
                    sourceExpr = $"{paramName}.{srcMember.Name}";
                    expressionExpr = $"{paramName}.{srcMember.Name}";
                }

                assignments.Add(new MemberAssignmentModel(
                    destMemberName: destMember.Name,
                    sourceExpression: sourceExpr,
                    ignoreIfNull: memberIgnoreIfNull,
                    nullCheckExpression: nullCheckExpr,
                    isInitOnly: initOnly,
                    expressionAssignment: excludeFromExpression ? null : expressionExpr,
                    ignoreIfDefault: memberIgnoreIfDefault,
                    conditionMethodName: conditionMethodName,
                    conditionArgumentType: conditionArgumentType,
                    sourceMemberName: srcMember.Name,
                    sourceMemberType: srcMember.Type.ToDisplayString()));
            }
            else if (pair.Strategy == PairStrategy.Enum)
            {
                // Enum-to-enum mapping
                var paramName = srcParamName;

                if (enumMappingStrategy == 1) // ByName
                {
                    // Imperative: switch expression. Expression-tree mode: chained ternary
                    // (switch expressions are not allowed in expression-tree lambdas).
                    var srcEnumType = (INamedTypeSymbol)srcMember.Type;
                    var destEnumType = (INamedTypeSymbol)destMember.Type;
                    var destMemberNames = new HashSet<string>(
                        destEnumType.GetMembers().OfType<IFieldSymbol>()
                            .Where(f => f.HasConstantValue)
                            .Select(f => f.Name));

                    var srcEnumMembers = srcEnumType.GetMembers().OfType<IFieldSymbol>()
                        .Where(f => f.HasConstantValue)
                        .ToList();

                    var switchArms = new List<string>();
                    var ternaryArms = new List<string>();
                    var srcAccess = $"{paramName}.{srcMember.Name}";

                    foreach (var srcField in srcEnumMembers)
                    {
                        if (destMemberNames.Contains(srcField.Name))
                        {
                            switchArms.Add($"{BuildShortTypeName(srcEnumType)}.{srcField.Name} => {BuildShortTypeName(destEnumType)}.{srcField.Name}");
                            ternaryArms.Add($"{srcAccess} == {BuildShortTypeName(srcEnumType)}.{srcField.Name} ? {BuildShortTypeName(destEnumType)}.{srcField.Name}");
                        }
                        else
                        {
                            // FKF212: source enum member missing in destination
                            diagnostics.Add(DiagnosticInfo.Create(
                                ForgeDiagnostics.EnumMemberMissing,
                                GetSafeLocation(method),
                                srcField.Name,
                                srcEnumType.Name,
                                destEnumType.Name));
                            switchArms.Add($"{BuildShortTypeName(srcEnumType)}.{srcField.Name} => throw new InvalidOperationException(\"No mapping for {srcEnumType.Name}.{srcField.Name}\")");
                            // Expression-tree mode can't throw; fall through to default arm instead.
                            // (The imperative method preserves the throw-on-missing semantics.)
                        }
                    }

                    switchArms.Add($"_ => throw new InvalidOperationException($\"Unknown enum value: {{{srcAccess}}}\")");
                    var switchExpr = $"{srcAccess} switch {{ {string.Join(", ", switchArms)} }}";

                    // Expression-tree form: nested ternary with default fallback.
                    // Requires at least one mapped arm; if every source member is missing,
                    // we still emit `default(Dest)` so the expression is well-formed.
                    string ternaryExpr;
                    if (ternaryArms.Count == 0)
                    {
                        ternaryExpr = $"default({BuildShortTypeName(destEnumType)})";
                    }
                    else
                    {
                        ternaryExpr = string.Join(" : ", ternaryArms) + $" : default({BuildShortTypeName(destEnumType)})";
                    }

                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.EnumNameMapping,
                        GetSafeLocation(method),
                        key,
                        srcMember.Type.ToDisplayString(),
                        destMember.Type.ToDisplayString()));

                    assignments.Add(new MemberAssignmentModel(
                        destMemberName: destMember.Name,
                        sourceExpression: switchExpr,
                        ignoreIfNull: memberIgnoreIfNull,
                        nullCheckExpression: nullCheckExpr,
                        isInitOnly: initOnly,
                        expressionAssignment: excludeFromExpression ? null : ternaryExpr,
                        ignoreIfDefault: memberIgnoreIfDefault,
                        conditionMethodName: conditionMethodName,
                        conditionArgumentType: conditionArgumentType,
                        sourceMemberName: srcMember.Name,
                        sourceMemberType: srcMember.Type.ToDisplayString()));
                }
                else // Cast (default)
                {
                    var destEnumType = (INamedTypeSymbol)destMember.Type;
                    var castExpr = $"({BuildShortTypeName(destEnumType)}){paramName}.{srcMember.Name}";

                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.EnumCastMapping,
                        GetSafeLocation(method),
                        key,
                        srcMember.Type.ToDisplayString(),
                        destMember.Type.ToDisplayString()));

                    assignments.Add(new MemberAssignmentModel(
                        destMemberName: destMember.Name,
                        sourceExpression: castExpr,
                        ignoreIfNull: memberIgnoreIfNull,
                        nullCheckExpression: nullCheckExpr,
                        isInitOnly: initOnly,
                        expressionAssignment: excludeFromExpression ? null : castExpr,
                        ignoreIfDefault: memberIgnoreIfDefault,
                        conditionMethodName: conditionMethodName,
                        conditionArgumentType: conditionArgumentType,
                        sourceMemberName: srcMember.Name,
                        sourceMemberType: srcMember.Type.ToDisplayString()));
                }
            }
            else if (pair.Strategy == PairStrategy.EnumString && TryResolveEnumStringMapping(srcMember.Type, destMember.Type, srcParamName, srcMember.Name, srcSymbolForNull, destSymbolForNull, out var enumStringExpr))
            {
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.EnumStringMapping,
                    GetSafeLocation(method),
                    key,
                    srcMember.Type.ToDisplayString(),
                    destMember.Type.ToDisplayString()));

                assignments.Add(new MemberAssignmentModel(
                    destMemberName: destMember.Name,
                    sourceExpression: enumStringExpr,
                    ignoreIfNull: memberIgnoreIfNull,
                    nullCheckExpression: nullCheckExpr,
                    isInitOnly: initOnly,
                    expressionAssignment: excludeFromExpression ? null : enumStringExpr,
                    ignoreIfDefault: memberIgnoreIfDefault,
                    conditionMethodName: conditionMethodName,
                    conditionArgumentType: conditionArgumentType,
                    sourceMemberName: srcMember.Name,
                    sourceMemberType: srcMember.Type.ToDisplayString()));
            }
            else if (pair.Strategy == PairStrategy.Dictionary && TryResolveDictionaryMapping(srcMember.Type, destMember.Type, pair.Element!, forgeClass, srcParamName, srcMember.Name, out var dictExpr, diagnostics))
            {
                if (pair.Element!.Mapper != null)
                    usedMappers.Add(pair.Element.Mapper.Name);
                assignments.Add(new MemberAssignmentModel(
                    destMemberName: destMember.Name,
                    sourceExpression: dictExpr,
                    ignoreIfNull: memberIgnoreIfNull,
                    nullCheckExpression: nullCheckExpr,
                    isInitOnly: initOnly,
                    ignoreIfDefault: memberIgnoreIfDefault,
                    conditionMethodName: conditionMethodName,
                    conditionArgumentType: conditionArgumentType,
                    sourceMemberName: srcMember.Name,
                    sourceMemberType: srcMember.Type.ToDisplayString()));
            }
            else if (pair.Strategy == PairStrategy.Collection && TryResolveCollectionMapping(srcMember.Type, destMember.Type, pair.Element!, forgeClass, srcParamName, srcMember.Name, out var collectionExpr, out var collectionInfo, diagnostics))
            {
                if (pair.Element!.Mapper != null)
                    usedMappers.Add(pair.Element.Mapper.Name);
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.CollectionMapping,
                    GetSafeLocation(method),
                    key,
                    srcMember.Type.ToDisplayString(),
                    destMember.Type.ToDisplayString()));

                var nullFallbackInt = GetForgeMapNullFallback(destSymbolForNull);

                if (ValidateNullFallbackConflicts(memberIgnoreIfNull, nullFallbackInt, destMember.Name, srcMember.Type, method, diagnostics))
                {
                    hasTypeMismatch = true;
                    continue;
                }

                // Apply NullFallback to collection if source is reference type
                // Generate the correct fallback from the start instead of string replacement
                if (srcMember.Type.IsReferenceType && nullFallbackInt == 1 && collectionInfo != null) // DefaultConstruct
                {
                    // Generate typed fallback matching the destination collection shape
                    var destElem = GetCollectionElementType(destMember.Type);
                    var elemName = destElem != null ? BuildShortTypeName(destElem) : "object";
                    string typedFallback = collectionInfo.DestinationSuffix switch
                    {
                        ".ToArray()" => $"Array.Empty<{elemName}>()",
                        ".ToHashSet()" => $"new HashSet<{elemName}>()",
                        ".ToImmutableArray()" => $"ImmutableArray<{elemName}>.Empty",
                        ".ToImmutableList()" => $"ImmutableList<{elemName}>.Empty",
                        ".ToImmutableHashSet()" => $"ImmutableHashSet<{elemName}>.Empty",
                        ".ToList().AsReadOnly()" => $"new List<{elemName}>().AsReadOnly()",
                        _ => $"new List<{elemName}>()"  // default to List<T> if suffix is unrecognized
                    };
                    collectionExpr = BuildCollectionExpressionWithFallback(
                        collectionInfo.SourceAccessor!,
                        collectionInfo.ElementForgeMethod,
                        collectionInfo.DestinationSuffix,
                        fallback: typedFallback);
                }

                // Expression-mode translatability rules:
                //  - Materializer must be .ToList() or .ToArray() (others not translated by EF)
                //  - IgnoreIfNull semantics have no expression-tree equivalent
                string? exprAssign = null;
                bool needsInlining = false;
                if (collectionInfo != null && collectionInfo.ExpressionMaterializer != null && !excludeFromExpression)
                {
                    if (collectionInfo.SameElementType)
                    {
                        // Same element type: just materialize. No null guard in expression form — a
                        // collection navigation is never null in SQL, and EF can't translate the test
                        // (it would load the whole child table client-side and join it twice).
                        exprAssign = $"{collectionInfo.SourceAccessor}{collectionInfo.ExpressionMaterializer}";
                    }
                    else
                    {
                        // Different element type: defer to post-pass to inline the element body.
                        needsInlining = true;
                    }
                }
                // IgnoreIfNull/IgnoreIfDefault/Condition already reported centrally above.
                // Only report the materializer-specific reason here.
                else if (generateExpression && !excludeFromExpression)
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.ExpressionMemberExcluded,
                        GetSafeLocation(method),
                        destMember.Name,
                        "non-translatable collection materializer"));
                }

                assignments.Add(new MemberAssignmentModel(
                    destMemberName: destMember.Name,
                    sourceExpression: collectionExpr,
                    ignoreIfNull: memberIgnoreIfNull,
                    nullCheckExpression: nullCheckExpr,
                    isInitOnly: initOnly,
                    expressionAssignment: exprAssign,
                    collectionElementForgeMethod: needsInlining ? collectionInfo?.ElementForgeMethod : null,
                    collectionSourceAccessor: needsInlining ? collectionInfo?.SourceAccessor : null,
                    collectionMaterializer: needsInlining ? collectionInfo?.ExpressionMaterializer : null,
                    collectionSourceIsRefType: needsInlining && collectionInfo != null && collectionInfo.SourceIsRefType,
                    nestedForgeNullFallback: nullFallbackInt,
                    ignoreIfDefault: memberIgnoreIfDefault,
                    conditionMethodName: conditionMethodName,
                    conditionArgumentType: conditionArgumentType,
                    sourceMemberName: srcMember.Name,
                    sourceMemberType: srcMember.Type.ToDisplayString()));
            }
            else if (pair.Strategy == PairStrategy.Converter)
            {
                var converterName = pair.Method!.CallName;
                // Type converter found
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.ConverterUsed,
                    GetSafeLocation(method),
                    key, converterName!,
                    srcMember.Type.ToDisplayString(),
                    destMember.Type.ToDisplayString()));

                // Custom converter calls are not translatable by EF: user-defined static methods
                // have no SQL equivalent. Exclude from the expression property and emit FKF506.
                // IgnoreIfNull/IgnoreIfDefault/Condition already reported centrally above.
                if (generateExpression && !excludeFromExpression)
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.ExpressionMemberExcluded,
                        GetSafeLocation(method),
                        destMember.Name,
                        $"custom converter '{converterName}' is not translatable to SQL"));
                }

                assignments.Add(new MemberAssignmentModel(
                    destMemberName: destMember.Name,
                    sourceExpression: $"{converterName}({srcParamName}.{srcMember.Name})",
                    ignoreIfNull: memberIgnoreIfNull,
                    nullCheckExpression: nullCheckExpr,
                    isInitOnly: initOnly,
                    ignoreIfDefault: memberIgnoreIfDefault,
                    conditionMethodName: conditionMethodName,
                    conditionArgumentType: conditionArgumentType,
                    sourceMemberName: srcMember.Name,
                    sourceMemberType: srcMember.Type.ToDisplayString()));
            }
            else if (pair.Strategy == PairStrategy.Mapper)
            {
                // Generic forge method: the mapper parameter converts the member. Like a nested forge method, a
                // null source value isn't passed to it: the member gets the destination type's default (or a new
                // instance with NullFallback = DefaultConstruct).
                var mapperName = pair.Mapper!.Name;
                usedMappers.Add(mapperName);
                var srcAccess = $"{srcParamName}.{srcMember.Name}";
                var nullFallbackInt = GetForgeMapNullFallback(destSymbolForNull);
                if (ValidateNullFallbackConflicts(memberIgnoreIfNull, nullFallbackInt, destMember.Name, srcMember.Type, method, diagnostics))
                {
                    hasTypeMismatch = true;
                    continue;
                }
                var fallbackExpr = nullFallbackInt == 1 ? $"new {BuildShortTypeName(destMember.Type)}()" : "default!";

                assignments.Add(new MemberAssignmentModel(
                    destMemberName: destMember.Name,
                    sourceExpression: BuildMapperCall(mapperName, srcAccess, srcMember.Type, fallbackExpr),
                    ignoreIfNull: memberIgnoreIfNull,
                    nullCheckExpression: nullCheckExpr,
                    isInitOnly: initOnly,
                    ignoreIfDefault: memberIgnoreIfDefault,
                    conditionMethodName: conditionMethodName,
                    conditionArgumentType: conditionArgumentType,
                    sourceMemberName: srcMember.Name,
                    sourceMemberType: srcMember.Type.ToDisplayString()));
            }
            else if (pair.Strategy == PairStrategy.ImplicitConversion)
            {
                var isLossy = pair.IsLossy;
                // Implicit conversion available
                if (isLossy)
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.LossyImplicitConversion,
                        GetSafeLocation(method),
                        key,
                        srcMember.Type.ToDisplayString(),
                        destMember.Type.ToDisplayString()));
                }

                // Direct assignment with implicit conversion
                var srcAccessor = $"{srcParamName}.{srcMember.Name}";
                assignments.Add(new MemberAssignmentModel(
                    destMemberName: destMember.Name,
                    sourceExpression: srcAccessor,
                    ignoreIfNull: memberIgnoreIfNull,
                    nullCheckExpression: nullCheckExpr,
                    isInitOnly: initOnly,
                    expressionAssignment: excludeFromExpression ? null : srcAccessor,
                    ignoreIfDefault: memberIgnoreIfDefault,
                    conditionMethodName: conditionMethodName,
                    conditionArgumentType: conditionArgumentType,
                    sourceMemberName: srcMember.Name,
                    sourceMemberType: srcMember.Type.ToDisplayString()));
            }
            else
            {
                // Nested forge method for the whole member type (or, with nested forging off, one that would map it)
                if (pair.Method != null && !pair.ViaElement &&
                    (pair.Strategy == PairStrategy.Nested || pair.Strategy == PairStrategy.NestedDisabled))
                    ReportShadowedNestedForge(pair.Method, forgeClass, srcMember.Type, destMember.Type, destMember.Name, diagnostics);
                string? nestedMethodName = pair.Strategy == PairStrategy.Nested ? pair.Method!.CallName : null;

                if (nestedMethodName != null)
                {
                    var srcAccess = $"{srcParamName}.{srcMember.Name}";
                    var nullFallbackInt = GetForgeMapNullFallback(destSymbolForNull);

                    if (ValidateNullFallbackConflicts(memberIgnoreIfNull, nullFallbackInt, destMember.Name, srcMember.Type, method, diagnostics))
                    {
                        hasTypeMismatch = true;
                        continue;
                    }

                    string nestedExpr;
                    // Null-safe nested access: if source member is a reference type, guard against null
                    if (srcMember.Type.IsReferenceType)
                    {
                        string fallbackExpr;
                        if (nullFallbackInt == 1) // DefaultConstruct
                        {
                            fallbackExpr = $"new {BuildShortTypeName(destMember.Type)}()";
                        }
                        else // 0 = Null (default)
                        {
                            fallbackExpr = "null";
                        }
                        nestedExpr = $"{srcAccess} != null ? {nestedMethodName}({srcAccess}) : {fallbackExpr}";
                    }
                    else
                    {
                        nestedExpr = $"{nestedMethodName}({srcAccess})";
                    }

                    // For expression mode, defer the actual inlining to codegen time when the
                    // nested method's emittable assignments are available. The model carries the
                    // metadata; GenerateExpressionProperty resolves it.
                    assignments.Add(new MemberAssignmentModel(
                        destMemberName: destMember.Name,
                        sourceExpression: nestedExpr,
                        ignoreIfNull: memberIgnoreIfNull,
                        nullCheckExpression: nullCheckExpr,
                        isInitOnly: initOnly,
                        nestedForgeMethodName: nestedMethodName,
                        nestedForgeSourceAccessor: srcAccess,
                        nestedForgeSourceIsRefType: srcMember.Type.IsReferenceType,
                        nestedForgeNullFallback: nullFallbackInt,
                        ignoreIfDefault: memberIgnoreIfDefault,
                        conditionMethodName: conditionMethodName,
                        conditionArgumentType: conditionArgumentType,
                        sourceMemberName: srcMember.Name,
                        sourceMemberType: srcMember.Type.ToDisplayString()));
                }
                else if (pair.Strategy != PairStrategy.NestedDisabled)
                {
                    // FKF200: incompatible types, no forge conversion available — block generation
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.IncompatibleMemberTypes,
                        GetSafeLocation(method),
                        key,
                        srcMember.Type.ToDisplayString(),
                        destMember.Type.ToDisplayString()));
                    hasTypeMismatch = true;
                }
                // else: NestedDisabled (the member, or its collection elements / dictionary values, need a nested
                // forge method but AllowNestedForging is off) → FKF300 reported by the analyzer, generator skips
            }
        }

        if (hasTypeMismatch)
            return (null, diagnostics);

        // Detect before/after hooks
        string? beforeHookName = null;
        string? afterHookName = null;
        var beforeName = $"OnBefore{method.Name}";
        var afterName = $"OnAfter{method.Name}";

        foreach (var declared in forgeClass.GetMembers().OfType<IMethodSymbol>())
        {
            // A generic hook of a generic forge method may name its type parameters differently: compare its
            // parameters once its type arguments are inferred from the forge method's types (the call infers the same)
            var m = declared;
            if (declared.IsGenericMethod && declared.IsStatic && declared.IsPartialDefinition && declared.ReturnsVoid &&
                (declared.Name == beforeName || declared.Name == afterName))
            {
                var hookArguments = declared.Name == beforeName
                    ? new ITypeSymbol[] { sourceType }
                    : new ITypeSymbol[] { sourceType, destType };
                if (ForgeMatching.TryConstructForParameters(declared, hookArguments, compilation) is not IMethodSymbol constructed)
                    continue;
                m = constructed;
            }
            bool isPartialDefinition = declared.IsPartialDefinition;
            if (m.IsStatic && isPartialDefinition && m.ReturnsVoid && m.Name == beforeName &&
                m.Parameters.Length == 1 &&
                m.Parameters[0].RefKind == RefKind.None &&
                m.Parameters[0].Type.ToDisplayString() == sourceType.ToDisplayString())
            {
                beforeHookName = beforeName;
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.BeforeHookDetected,
                    GetSafeLocation(method),
                    beforeName, method.Name));
            }
            if (m.IsStatic && isPartialDefinition && m.ReturnsVoid && m.Name == afterName &&
                m.Parameters.Length == 2 &&
                m.Parameters[0].RefKind == RefKind.None &&
                m.Parameters[1].RefKind == RefKind.None &&
                m.Parameters[0].Type.ToDisplayString() == sourceType.ToDisplayString() &&
                m.Parameters[1].Type.ToDisplayString() == destType.ToDisplayString())
            {
                afterHookName = afterName;
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.AfterHookDetected,
                    GetSafeLocation(method),
                    afterName, method.Name));
            }
        }

        // FKF505: hooks are not invoked from the generated expression property
        if (generateExpression && (beforeHookName != null || afterHookName != null))
        {
            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.ExpressionIgnoresHooks,
                GetSafeLocation(method),
                method.Name));
        }

        var accessibility = AccessibilityToString(method.DeclaredAccessibility);
        var sourceLocation = GetSafeLocation(method);
        var lineSpan = sourceLocation?.GetLineSpan();

        var methodModel = new ForgeMethodModel(
            methodName: method.Name,
            accessibility: accessibility,
            sourceTypeFqn: sourceType.ToDisplayString(),
            sourceTypeShortName: BuildShortTypeName(sourceType),
            sourceParameterName: srcParamName,
            destTypeFqn: destType.ToDisplayString(),
            destTypeShortName: BuildShortTypeName(destType),
            construction: construction,
            assignments: assignments,
            nestedMethods: [],
            methodKind: methodKind,
            destParameterName: destParameterName,
            beforeHookName: beforeHookName,
            afterHookName: afterHookName,
            sourceFilePath: lineSpan?.Path,
            sourceLineNumber: (lineSpan?.StartLinePosition.Line ?? -1) + 1,
            generateExpression: generateExpression);

        return (methodModel, diagnostics);
    }

    private static (ForgeMethodModel? Model, List<DiagnosticInfo> Diagnostics) ExtractCollectionProjectMethod(
        IMethodSymbol method,
        INamedTypeSymbol forgeClass,
        ITypeSymbol sourceCollType,
        ITypeSymbol destCollType,
        ITypeSymbol srcElemType,
        ITypeSymbol destElemType,
        string srcParamName,
        List<DiagnosticInfo> diagnostics,
        Microsoft.CodeAnalysis.Compilation? compilation = null,
        IReadOnlyList<string>? includedForgeClasses = null,
        IReadOnlyList<TypeMapper>? mappers = null,
        HashSet<string>? usedMappers = null)
    {
        var accessibility = AccessibilityToString(method.DeclaredAccessibility);
        var srcShort = BuildShortTypeName(sourceCollType);
        var destShort = BuildShortTypeName(destCollType);

        string? elementTransform;
        var srcElemDisplay = srcElemType.ToDisplayString();
        var destElemDisplay = destElemType.ToDisplayString();
        var x = ElementVariable;

        if (srcElemDisplay == destElemDisplay)
        {
            // Same element type — identity projection (direct materialisation, no Select)
            elementTransform = null;
        }
        else if (ForgeMatching.FindMapper(mappers, srcElemType, destElemType) is TypeMapper elementMapper)
        {
            // Generic forge method: the mapper parameter converts each element
            elementTransform = $"{x} => {elementMapper.Name}({x})";
            usedMappers?.Add(elementMapper.Name);
        }
        else
        {
            // Try to find a forge method that converts srcElem → destElem
            if (FindNestedForgeMethod(forgeClass, srcElemType, destElemType, out var nestedName, compilation, includedForgeClasses, diagnostics, method.Name) && nestedName != null)
            {
                elementTransform = $"{x} => {nestedName}({x})";
            }
            // Try to find a [ForgeConverter] method
            else if (FindConverterMethod(forgeClass, srcElemType, destElemType, out var converterName, compilation, includedForgeClasses) && converterName != null)
            {
                elementTransform = $"{x} => {converterName}({x})";
            }
            else
            {
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.IncompatibleMemberTypes,
                    GetSafeLocation(method),
                    method.Name,
                    srcElemDisplay,
                    destElemDisplay));
                return (null, diagnostics);
            }
        }

        // Determine materialization suffix for the destination collection type
        string suffix;
        if (IsImmutableArrayType(destCollType))
            suffix = ".ToImmutableArray()";
        else if (IsImmutableListType(destCollType))
            suffix = ".ToImmutableList()";
        else if (IsImmutableHashSetType(destCollType))
            suffix = ".ToImmutableHashSet()";
        else if (IsReadOnlyCollectionType(destCollType))
            suffix = ".ToList().AsReadOnly()";
        else if (destCollType is IArrayTypeSymbol || destCollType.OriginalDefinition.ToDisplayString() == "T[]"
                 || (destCollType.Name == "Array"))
            suffix = ".ToArray()";
        else if (IsHashSetType(destCollType))
            suffix = ".ToHashSet()";
        else
            suffix = ".ToList()";

        string projExpr = elementTransform == null
            ? $"{srcParamName}{suffix}"  // direct materialisation (no transform needed)
            : $"{srcParamName}.Select({elementTransform}){suffix}";

        // Null-safe guard when source collection is a reference type
        bool srcIsRefType = sourceCollType.IsReferenceType;
        string fullExpr;
        if (srcIsRefType)
        {
            // ImmutableArray<T> is a struct — use default for null case
            if (IsImmutableArrayType(destCollType))
                fullExpr = $"{srcParamName} != null ? {projExpr} : default";
            else
                fullExpr = $"{srcParamName} != null ? {projExpr} : null";
        }
        else
        {
            fullExpr = projExpr;
        }

        var location = GetSafeLocation(method);
        var lineNumber = GetSafeLineNumber(method);

        var model = new ForgeMethodModel(
            methodName: method.Name,
            accessibility: accessibility,
            sourceTypeFqn: sourceCollType.ToDisplayString(),
            sourceTypeShortName: srcShort,
            sourceParameterName: srcParamName,
            destTypeFqn: destCollType.ToDisplayString(),
            destTypeShortName: destShort,
            construction: new ConstructionModel(ConstructionKind.Parameterless, new System.Collections.Generic.List<ConstructorArgModel>()),
            assignments: new System.Collections.Generic.List<MemberAssignmentModel>(),
            nestedMethods: new System.Collections.Generic.List<ForgeMethodModel>(),
            methodKind: ForgeMethodKind.CollectionProject,
            sourceFilePath: location?.SourceTree?.FilePath,
            sourceLineNumber: lineNumber,
            collectionProjectExpression: fullExpr);

        return (model, diagnostics);
    }

    private static (ForgeMethodModel? Model, List<DiagnosticInfo> Diagnostics) ExtractDictionaryProjectMethod(
        IMethodSymbol method,
        INamedTypeSymbol forgeClass,
        ITypeSymbol sourceDictType,
        ITypeSymbol destDictType,
        ITypeSymbol srcKeyType,
        ITypeSymbol srcValType,
        ITypeSymbol destKeyType,
        ITypeSymbol destValType,
        string srcParamName,
        List<DiagnosticInfo> diagnostics,
        Microsoft.CodeAnalysis.Compilation? compilation = null,
        IReadOnlyList<string>? includedForgeClasses = null,
        IReadOnlyList<TypeMapper>? mappers = null,
        HashSet<string>? usedMappers = null)
    {
        var accessibility = AccessibilityToString(method.DeclaredAccessibility);
        var srcShort = BuildShortTypeName(sourceDictType);
        var destShort = BuildShortTypeName(destDictType);
        var concreteDictShort = GetConcreteDictShortName(destDictType, destKeyType, destValType);

        if (srcKeyType.ToDisplayString() != destKeyType.ToDisplayString())
        {
            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.IncompatibleMemberTypes,
                GetSafeLocation(method),
                method.Name,
                srcKeyType.ToDisplayString(),
                destKeyType.ToDisplayString()));
            return (null, diagnostics);
        }

        string valueTransform;
        var srcValDisplay = srcValType.ToDisplayString();
        var destValDisplay = destValType.ToDisplayString();

        if (srcValDisplay == destValDisplay)
        {
            valueTransform = "";
        }
        else if (ForgeMatching.FindMapper(mappers, srcValType, destValType) is TypeMapper valueMapper)
        {
            // Generic forge method: the mapper parameter converts each value
            valueTransform = $"{valueMapper.Name}({EntryVariable}.Value)";
            usedMappers?.Add(valueMapper.Name);
        }
        else if (FindNestedForgeMethod(forgeClass, srcValType, destValType, out var nestedName, compilation, includedForgeClasses, diagnostics, method.Name) && nestedName != null)
        {
            valueTransform = $"{nestedName}({EntryVariable}.Value)";
        }
        else if (FindConverterMethod(forgeClass, srcValType, destValType, out var converterName, compilation, includedForgeClasses) && converterName != null)
        {
            valueTransform = $"{converterName}({EntryVariable}.Value)";
        }
        else
        {
            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.IncompatibleMemberTypes,
                GetSafeLocation(method),
                method.Name,
                srcValDisplay,
                destValDisplay));
            return (null, diagnostics);
        }

        var location = GetSafeLocation(method);
        var lineNumber = GetSafeLineNumber(method);

        var model = new ForgeMethodModel(
            methodName: method.Name,
            accessibility: accessibility,
            sourceTypeFqn: sourceDictType.ToDisplayString(),
            sourceTypeShortName: srcShort,
            sourceParameterName: srcParamName,
            destTypeFqn: destDictType.ToDisplayString(),
            destTypeShortName: destShort,
            construction: new ConstructionModel(ConstructionKind.Parameterless, new System.Collections.Generic.List<ConstructorArgModel>()),
            assignments: new System.Collections.Generic.List<MemberAssignmentModel>(),
            nestedMethods: new System.Collections.Generic.List<ForgeMethodModel>(),
            methodKind: ForgeMethodKind.DictionaryProject,
            sourceFilePath: location?.SourceTree?.FilePath,
            sourceLineNumber: lineNumber,
            collectionProjectExpression: valueTransform,
            concreteDictInstantiationName: concreteDictShort);

        return (model, diagnostics);
    }

    private static (ForgeMethodModel? Model, List<DiagnosticInfo> Diagnostics) ExtractDictionaryToObjectMethod(
        IMethodSymbol method,
        INamedTypeSymbol forgeClass,
        ITypeSymbol sourceDictType,
        INamedTypeSymbol destType,
        ITypeSymbol srcDictVal,
        string srcParamName,
        List<DiagnosticInfo> diagnostics,
        Microsoft.CodeAnalysis.Compilation? compilation = null,
        IReadOnlyList<string>? includedForgeClasses = null)
    {
        var accessibility = AccessibilityToString(method.DeclaredAccessibility);
        var srcShort = BuildShortTypeName(sourceDictType);
        var destShort = BuildShortTypeName(destType);

        // Get destination members (properties/fields)
        var destMembers = CollectMembers(destType, includeFields: false, null, null, isSourceSide: false, forgeAssembly: forgeClass.ContainingAssembly);

        // Get dictionary mapping policies
        var dictAttr = GetForgeDictionaryAttribute(method);
        var (keyCasing, missingKey, nullValue) = GetDictionaryPolicies(dictAttr);

        // FKF702: Check if ReturnNull policy is used on non-nullable members
        if (missingKey == 3) // ReturnNull
        {
            foreach (var kvp in destMembers)
            {
                // Members that can't be set are reported as FKF703 below, not here
                if (IsReadOnlyMember(destType, kvp.Key, forgeClass.ContainingAssembly)) continue;
                var memberType = kvp.Value.Type;
                // Check if type is nullable: either reference type or value type with nullable annotation
                var isNullable = memberType.IsReferenceType || memberType.NullableAnnotation == NullableAnnotation.Annotated;
                if (!isNullable)
                {
                    // Non-nullable type (both value types and reference types)
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.ReturnNullOnNonNullableType,
                        GetSafeLocation(method),
                        kvp.Value.Name,
                        memberType.ToDisplayString()));
                }
            }
        }

        // FKF701: Check if dictionary value type is supported (primitives, object, enums)
        if (!IsSupportedDictionaryValueType(srcDictVal))
        {
            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.UnsupportedDictionaryValueType,
                GetSafeLocation(method),
                srcDictVal.ToDisplayString()));
        }

        var location = GetSafeLocation(method);
        var lineNumber = GetSafeLineNumber(method);

        // For now, store dest member info in the assignments list even though we'll generate code differently
        // This allows GenerateMethodBody to access the destination member info
        var assignments = new System.Collections.Generic.List<MemberAssignmentModel>();
        foreach (var kvp in destMembers)
        {
            // The generated method assigns each value after `new T()`, so members that can only be set in
            // an object initializer (init) or not at all are skipped — FKF703, not code that doesn't compile.
            var notSettable = IsReadOnlyMember(destType, kvp.Key, forgeClass.ContainingAssembly) ? "read-only"
                : IsInitOnlyMember(destType, kvp.Key, forgeClass.ContainingAssembly) ? "init-only"
                : null;
            if (notSettable != null)
            {
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.DictionaryMemberNotSettable,
                    GetSafeLocation(method),
                    kvp.Value.Name,
                    destType.Name,
                    notSettable));
                continue;
            }

            var propertyName = kvp.Value.Name; // Use actual property name, not lowercased key
            var propertyType = kvp.Value.Type.ToDisplayString(); // Store type for casting during code generation
            assignments.Add(new MemberAssignmentModel(
                destMemberName: propertyName,
                sourceExpression: $"dict[\"{propertyName}\"]", // Placeholder; actual code generation in GenerateMethodBody
                isInitOnly: false, // init-only members are skipped above (FKF703)
                sourceMemberType: propertyType)); // Store type info for casting
        }

        var dictValueTypeString = srcDictVal?.ToDisplayString();
        var model = new ForgeMethodModel(
            methodName: method.Name,
            accessibility: accessibility,
            sourceTypeFqn: sourceDictType.ToDisplayString(),
            sourceTypeShortName: srcShort,
            sourceParameterName: srcParamName,
            destTypeFqn: destType.ToDisplayString(),
            destTypeShortName: destShort,
            construction: new ConstructionModel(ConstructionKind.Parameterless, new System.Collections.Generic.List<ConstructorArgModel>()),
            assignments: assignments,
            nestedMethods: new System.Collections.Generic.List<ForgeMethodModel>(),
            methodKind: ForgeMethodKind.DictionaryToObject,
            sourceFilePath: location?.SourceTree?.FilePath,
            sourceLineNumber: lineNumber,
            dictKeyCasingPolicy: keyCasing,
            dictMissingKeyPolicy: missingKey,
            dictNullValuePolicy: nullValue,
            dictValueType: dictValueTypeString);

        return (model, diagnostics);
    }

    private static (ForgeMethodModel? Model, List<DiagnosticInfo> Diagnostics) ExtractObjectToDictionaryMethod(
        IMethodSymbol method,
        INamedTypeSymbol forgeClass,
        INamedTypeSymbol sourceType,
        ITypeSymbol destDictType,
        ITypeSymbol destDictVal,
        string srcParamName,
        List<DiagnosticInfo> diagnostics,
        Microsoft.CodeAnalysis.Compilation? compilation = null,
        IReadOnlyList<string>? includedForgeClasses = null)
    {
        var accessibility = AccessibilityToString(method.DeclaredAccessibility);
        var srcShort = BuildShortTypeName(sourceType);
        var destShort = BuildShortTypeName(destDictType);

        // Get source members (properties/fields)
        var sourceMembers = CollectMembers(sourceType, includeFields: false, method, null, isSourceSide: true, forgeAssembly: forgeClass.ContainingAssembly);

        // Get dictionary mapping policies
        var dictAttr = GetForgeDictionaryAttribute(method);
        var (keyCasing, missingKey, nullValue) = GetDictionaryPolicies(dictAttr);

        var location = GetSafeLocation(method);
        var lineNumber = GetSafeLineNumber(method);

        // Store source member info in the assignments list
        var assignments = new System.Collections.Generic.List<MemberAssignmentModel>();
        foreach (var kvp in sourceMembers)
        {
            var propertyName = kvp.Value.Name; // Use actual property name, not lowercased key
            assignments.Add(new MemberAssignmentModel(
                destMemberName: propertyName, // Using destMemberName to store the property name as the dict key
                sourceExpression: $"{srcParamName}.{propertyName}", // Property accessor
                isInitOnly: false));
        }

        var model = new ForgeMethodModel(
            methodName: method.Name,
            accessibility: accessibility,
            sourceTypeFqn: sourceType.ToDisplayString(),
            sourceTypeShortName: srcShort,
            sourceParameterName: srcParamName,
            destTypeFqn: destDictType.ToDisplayString(),
            destTypeShortName: destShort,
            construction: new ConstructionModel(ConstructionKind.Parameterless, new System.Collections.Generic.List<ConstructorArgModel>()),
            assignments: assignments,
            nestedMethods: new System.Collections.Generic.List<ForgeMethodModel>(),
            methodKind: ForgeMethodKind.ObjectToDictionary,
            sourceFilePath: location?.SourceTree?.FilePath,
            sourceLineNumber: lineNumber,
            dictKeyCasingPolicy: keyCasing,
            dictMissingKeyPolicy: missingKey,
            dictNullValuePolicy: nullValue);

        return (model, diagnostics);
    }

    private static (ForgeMethodModel? Model, List<DiagnosticInfo> Diagnostics) ExtractPolymorphicDispatchMethod(
        IMethodSymbol method,
        INamedTypeSymbol forgeClass,
        List<AttributeData> polymorphicAttrs,
        string srcParamName,
        List<DiagnosticInfo> diagnostics,
        Microsoft.CodeAnalysis.Compilation compilation,
        IReadOnlyList<string>? includedForgeClasses = null)
    {
        var accessibility = AccessibilityToString(method.DeclaredAccessibility);
        var srcType = method.Parameters[0].Type;
        var destType = method.ReturnType;
        var srcFqn = srcType.ToDisplayString();
        var srcShort = BuildShortTypeName(srcType);
        var destFqn = destType.ToDisplayString();
        var destShort = BuildShortTypeName(destType);
        var location = GetSafeLocation(method);
        var lineNumber = GetSafeLineNumber(method);

        // Validate [ForgeMethod] options are not set (FKF804/FKF805)
        var forgeMethodAttr = GetForgeAttribute(method);
        if (forgeMethodAttr != null)
        {
            foreach (var namedArg in forgeMethodAttr.NamedArguments)
            {
                if (namedArg.Key == "GenerateExpression" && namedArg.Value.Value is true)
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.PolymorphicExpressionNotSupported,
                        location,
                        method.Name));
                }
                else
                {
                    var isDefault = namedArg.Key switch
                    {
                        "ShouldIncludeFields" => namedArg.Value.Value is false,
                        "AllowNestedForging" => namedArg.Value.Value is false,
                        "AllowFlattening" => namedArg.Value.Value is false,
                        "StrictMapping" => namedArg.Value.Value is false,
                        "MappingStrategy" => namedArg.Value.Value is int ms && ms == 0,
                        "IgnoreIfNull" => namedArg.Value.Value is int iinVal && iinVal == 0,
                        "ShareReference" => namedArg.Value.Value is int srVal && srVal == 0,
                        _ => true
                    };

                    if (!isDefault)
                    {
                        diagnostics.Add(DiagnosticInfo.Create(
                            ForgeDiagnostics.PolymorphicIncompatibleOptions,
                            location,
                            method.Name,
                            namedArg.Key));
                    }
                }
            }

            if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
                return (null, diagnostics);
        }

        // Collect all candidate methods from forge class + included classes
        var candidateMethods = new List<(IMethodSymbol Symbol, string ClassName)>();
        foreach (var m in forgeClass.GetMembers().OfType<IMethodSymbol>())
        {
            if (m.IsStatic && (m.IsPartialDefinition || m.PartialDefinitionPart != null))
                candidateMethods.Add((m, forgeClass.ToDisplayString()));
        }
        if (includedForgeClasses != null)
        {
            foreach (var includedFqn in includedForgeClasses)
            {
                // Unreachable in practice: [ForgeUses] validation already resolved this FQN with the
                // same lookup and reported FKF520 (dropping it) if resolution failed.
                var includedClass = ResolveTypeByDisplayName(compilation, includedFqn) as INamedTypeSymbol;
                if (includedClass == null) continue;
                foreach (var m in includedClass.GetMembers().OfType<IMethodSymbol>())
                {
                    if (m.IsStatic && (m.IsPartialDefinition || m.PartialDefinitionPart != null))
                        candidateMethods.Add((m, includedFqn));
                }
            }
        }

        var polymorphicMappings = new List<PolymorphicMappingModel>();
        var resolvedDerivedTypes = new List<INamedTypeSymbol>();
        var seenDerivedTypes = new HashSet<string>();

        foreach (var attr in polymorphicAttrs)
        {
            // FKF808: malformed attribute arguments
            if (attr.ConstructorArguments.Length < 2)
            {
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.PolymorphicInvalidArguments,
                    location,
                    method.Name,
                    "the attribute arguments could not be resolved; expected (typeof(DerivedType), nameof(MappingMethod))"));
                continue;
            }

            var derivedTypeArg = attr.ConstructorArguments[0];
            var methodNameArg = attr.ConstructorArguments[1];

            if (derivedTypeArg.Value is not INamedTypeSymbol derivedSourceType)
            {
                var found = (derivedTypeArg.Value as ITypeSymbol)?.ToDisplayString() ?? "null";
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.PolymorphicInvalidArguments,
                    location,
                    method.Name,
                    $"the derived source type must be a named type such as a class, record, or interface (found '{found}')"));
                continue;
            }
            if (methodNameArg.Value is not string targetMethodName)
            {
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.PolymorphicInvalidArguments,
                    location,
                    method.Name,
                    $"the mapping method name for derived type '{derivedSourceType.Name}' must not be null"));
                continue;
            }

            var derivedFqn = derivedSourceType.ToDisplayString();
            var derivedShort = derivedSourceType.Name;

            // FKF806: Duplicate derived source type
            if (!seenDerivedTypes.Add(derivedFqn))
            {
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.PolymorphicDuplicateSourceType,
                    location,
                    method.Name,
                    derivedShort));
                continue;
            }

            // FKF802: Derived source type must be assignable from method's source parameter type
            var conversion = compilation.ClassifyConversion(derivedSourceType, srcType);
            bool isDerivedFromSource = derivedFqn == srcFqn
                || conversion.IsIdentity
                || (conversion.IsImplicit && conversion.IsReference);
            if (!isDerivedFromSource)
            {
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.PolymorphicSourceTypeMismatch,
                    location,
                    method.Name,
                    derivedShort,
                    srcShort));
                continue;
            }

            // FKF800: Find the target method by name, excluding the dispatch method itself,
            // and requiring the method accepts the derived source type
            var targetCandidate = candidateMethods
                .FirstOrDefault(c => c.Symbol.Name == targetMethodName
                    && !SymbolEqualityComparer.Default.Equals(c.Symbol, method)
                    && c.Symbol.Parameters.Length == 1);

            if (targetCandidate.Symbol == null)
            {
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.PolymorphicMethodNotFound,
                    location,
                    method.Name,
                    targetMethodName));
                continue;
            }

            var targetMethod = targetCandidate.Symbol;

            // FKF801: Target method's return type must be assignable to dispatch return type
            var targetReturnType = targetMethod.ReturnType;
            var returnConversion = compilation.ClassifyConversion(targetReturnType, destType);
            bool returnTypeAssignable = targetReturnType.ToDisplayString() == destFqn
                || returnConversion.IsIdentity
                || (returnConversion.IsImplicit && returnConversion.IsReference);
            if (!returnTypeAssignable)
            {
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.PolymorphicReturnTypeMismatch,
                    location,
                    method.Name,
                    targetMethodName,
                    targetReturnType.ToDisplayString(),
                    destShort));
                continue;
            }

            // Qualify method name with class if it comes from an included class
            var qualifiedMethodName = targetMethodName;
            if (targetCandidate.ClassName != forgeClass.ToDisplayString())
            {
                var includedClass = ResolveTypeByDisplayName(compilation, targetCandidate.ClassName);
                if (includedClass != null)
                {
                    var fqClassName = includedClass.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    qualifiedMethodName = $"{fqClassName}.{targetMethodName}";
                }
            }

            polymorphicMappings.Add(new PolymorphicMappingModel(
                derivedSourceTypeFqn: derivedFqn,
                derivedSourceTypeShortName: derivedShort,
                methodName: qualifiedMethodName,
                methodReturnTypeFqn: targetReturnType.ToDisplayString()));
            resolvedDerivedTypes.Add(derivedSourceType);
        }

        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
            return (null, diagnostics);

        // FKF803: Unreachable pattern detection — uses resolved symbols directly
        for (int i = 0; i < resolvedDerivedTypes.Count; i++)
        {
            var currentType = resolvedDerivedTypes[i];

            for (int j = 0; j < i; j++)
            {
                var precedingType = resolvedDerivedTypes[j];

                var conv = compilation.ClassifyConversion(currentType, precedingType);
                if (conv.IsIdentity || (conv.IsImplicit && conv.IsReference))
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.PolymorphicUnreachablePattern,
                        location,
                        method.Name,
                        polymorphicMappings[i].DerivedSourceTypeShortName,
                        polymorphicMappings[j].DerivedSourceTypeShortName));
                    break;
                }
            }
        }

        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
            return (null, diagnostics);

        var model = new ForgeMethodModel(
            methodName: method.Name,
            accessibility: accessibility,
            sourceTypeFqn: srcFqn,
            sourceTypeShortName: srcShort,
            sourceParameterName: srcParamName,
            destTypeFqn: destFqn,
            destTypeShortName: destShort,
            construction: new ConstructionModel(ConstructionKind.None, new List<ConstructorArgModel>()),
            assignments: new List<MemberAssignmentModel>(),
            nestedMethods: new List<ForgeMethodModel>(),
            methodKind: ForgeMethodKind.PolymorphicDispatch,
            sourceFilePath: location?.SourceTree?.FilePath,
            sourceLineNumber: lineNumber,
            polymorphicMappings: polymorphicMappings);

        return (model, diagnostics);
    }

    private static string ApplyKeyCase(string propertyName, int keyCasingPolicy)
    {
        return keyCasingPolicy switch
        {
            0 => propertyName, // Exact
            1 => propertyName.ToLowerInvariant(), // IgnoreCase
            2 => ToCamelCase(propertyName), // CamelCase
            3 => ToSnakeCase(propertyName), // SnakeCase
            _ => propertyName
        };
    }

    private static string ToCamelCase(string str)
    {
        if (string.IsNullOrEmpty(str) || char.IsLower(str[0]))
            return str;
        return char.ToLowerInvariant(str[0]) + str.Substring(1);
    }

    private static string ToSnakeCase(string str)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < str.Length; i++)
        {
            if (char.IsUpper(str[i]) && i > 0)
                sb.Append('_');
            sb.Append(char.ToLowerInvariant(str[i]));
        }
        return sb.ToString();
    }

    private static string? GenerateParseExpression(string targetType, string stringVarName)
    {
        // For string dictionary values, generate appropriate parsing code
        return targetType switch
        {
            // Primitives
            "int" or "System.Int32" => $"int.Parse({stringVarName})",
            "long" or "System.Int64" => $"long.Parse({stringVarName})",
            "short" or "System.Int16" => $"short.Parse({stringVarName})",
            "byte" or "System.Byte" => $"byte.Parse({stringVarName})",
            "uint" or "System.UInt32" => $"uint.Parse({stringVarName})",
            "ulong" or "System.UInt64" => $"ulong.Parse({stringVarName})",
            "ushort" or "System.UInt16" => $"ushort.Parse({stringVarName})",
            "sbyte" or "System.SByte" => $"sbyte.Parse({stringVarName})",
            "double" or "System.Double" => $"double.Parse({stringVarName}, System.Globalization.CultureInfo.InvariantCulture)",
            "float" or "System.Single" => $"float.Parse({stringVarName}, System.Globalization.CultureInfo.InvariantCulture)",
            "decimal" or "System.Decimal" => $"decimal.Parse({stringVarName}, System.Globalization.CultureInfo.InvariantCulture)",
            "bool" or "System.Boolean" => $"bool.Parse({stringVarName})",
            "string" or "System.String" => stringVarName,
            // DateTime
            "System.DateTime" => $"System.DateTime.Parse({stringVarName}, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None)",
            // Guid
            "System.Guid" => $"System.Guid.Parse({stringVarName})",
            // For enums and other types, unsupported
            _ => null
        };
    }

    private static string GetCSharpKeyword(ITypeSymbol t) => t.SpecialType switch
    {
        SpecialType.System_Boolean => "bool",
        SpecialType.System_Byte => "byte",
        SpecialType.System_SByte => "sbyte",
        SpecialType.System_Int16 => "short",
        SpecialType.System_UInt16 => "ushort",
        SpecialType.System_Int32 => "int",
        SpecialType.System_UInt32 => "uint",
        SpecialType.System_Int64 => "long",
        SpecialType.System_UInt64 => "ulong",
        SpecialType.System_Single => "float",
        SpecialType.System_Double => "double",
        SpecialType.System_Decimal => "decimal",
        SpecialType.System_Char => "char",
        SpecialType.System_String => "string",
        SpecialType.System_Object => "object",
        _ => BuildShortTypeName(t)
    };

    /// <summary>Builds a short, unqualified name for a type, handling arrays and generic collections.</summary>
    private static string BuildShortTypeName(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol qualifyCandidate && NeedsQualifiedName(qualifyCandidate))
            return qualifyCandidate.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(QualifiedTypeFormat);
        if (type is IArrayTypeSymbol arr)
            return $"{BuildShortTypeName(arr.ElementType)}[]";
        if (type is INamedTypeSymbol named && named.IsGenericType)
        {
            var args = string.Join(", ", named.TypeArguments.Select(BuildShortTypeName));
            return $"{named.Name}<{args}>";
        }
        if (type.SpecialType != SpecialType.None)
        {
            return type.SpecialType switch
            {
                SpecialType.System_Boolean => "bool",
                SpecialType.System_Byte => "byte",
                SpecialType.System_SByte => "sbyte",
                SpecialType.System_Int16 => "short",
                SpecialType.System_UInt16 => "ushort",
                SpecialType.System_Int32 => "int",
                SpecialType.System_UInt32 => "uint",
                SpecialType.System_Int64 => "long",
                SpecialType.System_UInt64 => "ulong",
                SpecialType.System_Single => "float",
                SpecialType.System_Double => "double",
                SpecialType.System_Decimal => "decimal",
                SpecialType.System_Char => "char",
                SpecialType.System_String => "string",
                SpecialType.System_Object => "object",
                _ => type.Name
            };
        }
        return type is ITypeParameterSymbol ? ForgeMatching.EscapeIdentifier(type.Name) : type.Name;
    }

    // ─── Circular nested forge detection ───────────────────────────────────────

    /// <summary>
    /// Detects circular nested forge dependencies and emits FKF301 errors.
    /// Only checks methods that use nested forging (have assignments with NestedForgeMethodName set).
    /// </summary>
    private static void DetectCircularNestedForge(
        List<ForgeMethodModel> methodModels,
        List<IMethodSymbol> originalMethods,
        List<DiagnosticInfo> diagnostics)
    {
        var methodSymbolLookup = originalMethods.ToDictionary(m => m.Name, m => m);

        // Build adjacency graph: method name -> set of method names it calls via nested forge
        var graph = new Dictionary<string, HashSet<string>>();
        foreach (var method in methodModels)
        {
            var callees = new HashSet<string>();
            foreach (var assignment in method.Assignments)
            {
                if (assignment.NestedForgeMethodName != null)
                    callees.Add(assignment.NestedForgeMethodName);
                if (assignment.CollectionElementForgeMethod != null)
                    callees.Add(assignment.CollectionElementForgeMethod);
            }
            if (callees.Count > 0)
                graph[method.MethodName] = callees;
        }

        var cyclesFound = new HashSet<string>();

        // DFS from each node in the graph to detect cycles
        foreach (var startMethod in graph.Keys.ToList())
        {
            if (cyclesFound.Contains(startMethod)) continue;

            var recursionStack = new HashSet<string>();
            var path = new List<string>();

            if (DetectCycleDfs(startMethod, graph, recursionStack, path, out var cycle))
            {
                var cycleStr = string.Join(" → ", cycle);
                var methodSym = methodSymbolLookup.TryGetValue(cycle[0], out var sym) ? sym : null;

                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.CircularNestedForge,
                    GetSafeLocation(methodSym),
                    cycleStr));

                // Mark all methods in the cycle as found to avoid duplicate reports
                foreach (var m in cycle)
                    cyclesFound.Add(m);
            }
        }
    }

    /// <summary>
    /// DFS helper to detect cycles in the nested forge graph.
    /// Uses recursion stack to detect back edges (cycles).
    /// Returns true if a cycle is found, with the cycle nodes in order.
    /// </summary>
    private static bool DetectCycleDfs(
        string node,
        Dictionary<string, HashSet<string>> graph,
        HashSet<string> recursionStack,
        List<string> path,
        out List<string> cycle)
    {
        cycle = new List<string>();

        if (recursionStack.Contains(node))
        {
            // Cycle detected: build the cycle from node to current position
            var cycleStart = path.IndexOf(node);
            if (cycleStart >= 0)
                cycle = new List<string>(path.Skip(cycleStart));
            cycle.Add(node);
            return true;
        }

        recursionStack.Add(node);
        path.Add(node);

        if (graph.TryGetValue(node, out var callees))
        {
            foreach (var callee in callees)
            {
                if (DetectCycleDfs(callee, graph, recursionStack, path, out var foundCycle))
                {
                    cycle = foundCycle;
                    recursionStack.Remove(node);
                    path.RemoveAt(path.Count - 1);
                    return true;
                }
            }
        }

        recursionStack.Remove(node);
        path.RemoveAt(path.Count - 1);
        return false;
    }

    // ─── Expression inlining (Phase 5: nested forging) ────────────────────────

    /// <summary>
    /// Post-extraction pass that resolves nested-forge inlining for every method with
    /// <see cref="ForgeMethodModel.GenerateExpression"/> = true. Replaces each nested
    /// assignment's <see cref="MemberAssignmentModel.ExpressionAssignment"/> with the
    /// fully inlined expression body. Cycles are caught by DetectCircularNestedForge before
    /// this phase, so this pass can assume the graph is acyclic. Depth &gt; 5 → FKF508 (info).
    /// </summary>
    private static void ResolveExpressionInlining(
        List<ForgeMethodModel> methodModels,
        List<DiagnosticInfo> diagnostics,
        System.Threading.CancellationToken ct,
        IReadOnlyDictionary<string, Location?>? methodLocations = null)
    {
        var lookup = methodModels.ToDictionary(m => m.MethodName, m => m);

        for (int methodIndex = 0; methodIndex < methodModels.Count; methodIndex++)
        {
            var method = methodModels[methodIndex];
            if (!method.GenerateExpression) continue;
            ct.ThrowIfCancellationRequested();

            Location? methodLocation = null;
            methodLocations?.TryGetValue(method.MethodName, out methodLocation);

            int maxDepth = 0;
            var updatedAssignments = new List<MemberAssignmentModel>();
            bool anyUpdated = false;

            for (int i = 0; i < method.Assignments.Count; i++)
            {
                var assignment = method.Assignments[i];
                var updated = assignment;

                // IgnoreIfNull/IgnoreIfDefault/Condition guard a runtime assignment that has no
                // expression-tree equivalent — exclude the member instead of silently inlining an
                // unconditional nested-forge call that diverges from the imperative method.
                bool excludedByGuard = assignment.IgnoreIfNull || assignment.IgnoreIfDefault || assignment.ConditionMethodName != null;

                // Plain nested-forge member: inline the nested expression body directly.
                if (excludedByGuard && (assignment.NestedForgeMethodName != null || assignment.CollectionElementForgeMethod != null))
                {
                    updated = assignment.WithExpressionAssignment(null);
                    anyUpdated = true;
                    // FKF506 for all three guards is already reported during extraction
                    // (`excludeFromExpression` in ExtractForgeMethod); reporting here would duplicate it.
                }
                else if (assignment.NestedForgeMethodName != null && assignment.NestedForgeSourceAccessor != null)
                {
                    var visited = new HashSet<string> { method.MethodName };
                    var inlined = InlineNestedExpression(
                        assignment.NestedForgeMethodName,
                        assignment.NestedForgeSourceAccessor,
                        assignment.NestedForgeSourceIsRefType,
                        lookup,
                        visited,
                        depth: 1,
                        diagnostics: diagnostics,
                        outerMethodName: method.MethodName,
                        memberPath: assignment.DestMemberName,
                        location: methodLocation,
                        maxDepth: ref maxDepth,
                        failureReason: out var inlineFailure);

                    updated = assignment.WithExpressionAssignment(inlined);
                    anyUpdated = true;

                    // FKF506: nested forge method not resolvable in expression tree
                    if (inlined == null)
                    {
                        diagnostics.Add(DiagnosticInfo.Create(
                            ForgeDiagnostics.ExpressionMemberExcluded,
                            location: methodLocation,
                            assignment.DestMemberName,
                            inlineFailure ?? $"Nested forge method '{assignment.NestedForgeMethodName}' could not be inlined into the expression tree"));
                    }
                }
                // Collection with nested-forge element conversion: inline the per-element body
                // into a .Select(x => ...) lambda, then apply the materializer.
                else if (assignment.CollectionElementForgeMethod != null
                    && assignment.CollectionSourceAccessor != null
                    && assignment.CollectionMaterializer != null)
                {
                    var visited = new HashSet<string> { method.MethodName };
                    var element = TemporaryName("x", new[] { method.SourceParameterName });
                    // Pass the lambda variable as the outer accessor — the nested method's source param is substituted
                    // with the lambda variable. sourceIsRefType=false: elements inside a Select are
                    // not null-guarded individually (the outer collection guard handles bulk-null).
                    var elementBody = InlineNestedExpression(
                        assignment.CollectionElementForgeMethod,
                        outerAccessor: element,
                        sourceIsRefType: false,
                        lookup,
                        visited,
                        depth: 1,
                        diagnostics: diagnostics,
                        outerMethodName: method.MethodName,
                        memberPath: assignment.DestMemberName + "[]",
                        location: methodLocation,
                        maxDepth: ref maxDepth,
                        failureReason: out var elementFailure);

                    if (elementBody == null)
                    {
                        updated = assignment.WithExpressionAssignment(null);
                        anyUpdated = true;

                        diagnostics.Add(DiagnosticInfo.Create(
                            ForgeDiagnostics.ExpressionMemberExcluded,
                            location: methodLocation,
                            assignment.DestMemberName,
                            elementFailure ?? $"Collection element forge method '{assignment.CollectionElementForgeMethod}' could not be inlined into the expression tree"));
                    }
                    else
                    {
                        // No null guard in expression form: EF can't translate `collection == null`, so it
                        // would evaluate it client-side — loading every child column and joining twice.
                        // A collection navigation is never null in SQL (missing rows project as empty).
                        var selectExpr = $"{assignment.CollectionSourceAccessor}.Select({element} => {elementBody}){assignment.CollectionMaterializer}";
                        updated = assignment.WithExpressionAssignment(selectExpr);
                        anyUpdated = true;
                    }
                }

                updatedAssignments.Add(updated);
            }

            if (maxDepth >= ExpressionNestingErrorThreshold)
            {
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.ExpressionNestingDepthLimitExceeded,
                    location: methodLocation,
                    method.MethodName,
                    maxDepth));
            }
            else if (maxDepth > ExpressionNestingWarningThreshold)
            {
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.ExpressionDeepNesting,
                    location: methodLocation,
                    method.MethodName,
                    maxDepth));
            }

            if (anyUpdated)
            {
                methodModels[methodIndex] = method.WithAssignments(updatedAssignments);
            }
        }
    }

    /// <summary>
    /// Recursively inlines a nested forge method's expression body into the outer expression.
    /// Substitutes the nested method's source parameter name with the outer accessor expression.
    /// Returns null (with <paramref name="failureReason"/> set) when the nested method cannot be
    /// inlined at all. Individual members of the nested method that cannot be inlined are dropped
    /// from its object initializer and each is reported as FKF506 using its full member path.
    /// </summary>
    private static string? InlineNestedExpression(
        string nestedMethodName,
        string outerAccessor,
        bool sourceIsRefType,
        Dictionary<string, ForgeMethodModel> lookup,
        HashSet<string> visitedChain,
        int depth,
        List<DiagnosticInfo> diagnostics,
        string outerMethodName,
        string memberPath,
        Location? location,
        ref int maxDepth,
        out string? failureReason)
    {
        failureReason = null;

        if (!lookup.TryGetValue(nestedMethodName, out var nested))
        {
            // Calls into other forge classes are qualified (global::Ns.Class.Method); an unqualified name is a
            // method of this class that isn't generated — implemented by hand (FKF022)
            failureReason = nestedMethodName.Contains(".")
                ? $"nested forge method '{nestedMethodName}' is declared in another forge class and cannot be inlined into the expression tree"
                : $"nested forge method '{nestedMethodName}' is implemented by hand, so there is no generated body to inline into the expression tree";
            return null;
        }

        if (nested.MethodKind != ForgeMethodKind.Create)
        {
            failureReason = $"nested forge method '{nestedMethodName}' is not a create method and cannot be inlined into the expression tree";
            return null;
        }

        // Track maximum depth reached before checking limit
        if (depth > maxDepth) maxDepth = depth;

        // Prevent exceeding expression nesting depth limit (FKF509 is reported by the caller)
        if (depth >= ExpressionNestingErrorThreshold)
        {
            failureReason = $"the expression nesting depth limit ({ExpressionNestingErrorThreshold}) was reached";
            return null;
        }

        visitedChain.Add(nestedMethodName);
        try
        {
            // Constructor args (parameterized ctor only — parameterless emits "")
            string ctorArgs = "";
            if (nested.Construction.Kind == ConstructionKind.Parameterized)
            {
                if (nested.Construction.ConstructorArgs.Any(a => a.ExpressionAssignment == null))
                {
                    failureReason = $"a constructor argument of '{nested.DestTypeShortName}' has no expression-tree form";
                    return null;
                }
                ctorArgs = string.Join(", ",
                    nested.Construction.ConstructorArgs.Select(a =>
                        SubstituteParam(a.ExpressionAssignment!, nested.SourceParameterName, outerAccessor)));
            }
            else if (nested.Construction.Kind != ConstructionKind.Parameterless)
            {
                failureReason = $"'{nested.DestTypeShortName}' cannot be constructed inside an expression tree";
                return null;
            }

            // Property initializer body
            var ctorParamNames = new HashSet<string>(
                nested.Construction.ConstructorArgs.Select(a => a.ParameterName.ToLowerInvariant()));

            var bodyEntries = new List<string>();
            foreach (var a in nested.Assignments)
            {
                if (ctorParamNames.Contains(a.DestMemberName.ToLowerInvariant()))
                    continue;

                var innerPath = $"{memberPath}.{a.DestMemberName}";
                string? piece;
                string? dropReason = null;

                if (a.IgnoreIfNull || a.IgnoreIfDefault || a.ConditionMethodName != null)
                {
                    // Guards have no expression-tree equivalent. Inlining the member unconditionally
                    // would diverge from the imperative method, so it is excluded instead.
                    piece = null;
                    dropReason = "IgnoreIfNull, IgnoreIfDefault, or Condition has no equivalent in expression trees";
                }
                else if (a.NestedForgeMethodName != null && a.NestedForgeSourceAccessor != null)
                {
                    var subAccessor = SubstituteParam(a.NestedForgeSourceAccessor, nested.SourceParameterName, outerAccessor);
                    piece = InlineNestedExpression(
                        a.NestedForgeMethodName,
                        subAccessor,
                        a.NestedForgeSourceIsRefType,
                        lookup,
                        visitedChain,
                        depth + 1,
                        diagnostics,
                        outerMethodName,
                        innerPath,
                        location,
                        ref maxDepth,
                        out dropReason);
                }
                else if (a.ExpressionAssignment != null)
                {
                    piece = SubstituteParam(a.ExpressionAssignment, nested.SourceParameterName, outerAccessor);
                }
                else if (a.CollectionElementForgeMethod != null)
                {
                    piece = null;
                    dropReason = "collections with nested-forge elements are only inlined for top-level members of an expression";
                }
                else
                {
                    piece = null;
                    dropReason = "its mapping (for example a [ForgeConverter] call or a non-translatable collection materializer) has no expression-tree form";
                }

                if (piece == null)
                {
                    // FKF506: member dropped from the nested object initializer
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.ExpressionMemberExcluded,
                        location,
                        innerPath,
                        dropReason ?? "it could not be inlined into the expression tree"));
                    continue;
                }
                bodyEntries.Add($"{a.DestMemberName} = {piece}");
            }

            // Every member was dropped and no constructor argument carries a value: the nested object would
            // project no source data. Fail instead, so the outer member is excluded too (and counted as
            // such for FKF514) rather than projecting an empty `new T()`.
            bool anyDropped = bodyEntries.Count < nested.Assignments.Count(a => !ctorParamNames.Contains(a.DestMemberName.ToLowerInvariant()));
            if (bodyEntries.Count == 0 && ctorArgs == "" && anyDropped)
            {
                failureReason = $"no member of '{nested.DestTypeShortName}' could be expressed in an expression tree";
                return null;
            }

            string newExpr;
            if (bodyEntries.Count == 0 && ctorArgs == "")
                newExpr = $"new {nested.DestTypeShortName}()";
            else if (bodyEntries.Count == 0)
                newExpr = $"new {nested.DestTypeShortName}({ctorArgs})";
            else
                newExpr = $"new {nested.DestTypeShortName}({ctorArgs}) {{ {string.Join(", ", bodyEntries)} }}";

            if (sourceIsRefType)
                newExpr = $"{outerAccessor} == null ? null : {newExpr}";

            return newExpr;
        }
        finally
        {
            visitedChain.Remove(nestedMethodName);
        }
    }

    /// <summary>
    /// Word-boundary substitution of a parameter identifier with a replacement expression.
    /// Used to rewrite a nested forge method's body to refer to the outer source accessor.
    /// SECURITY NOTE: Uses regex escaping for safety, but is inherently fragile for string-based code generation.
    /// Consider migrating to expression-tree or SyntaxFactory APIs for future robustness.
    /// </summary>
    internal static string SubstituteParam(string expr, string oldParam, string newAccessor)
    {
        // Lookarounds instead of \b so an escaped identifier (@event) is matched too
        return Regex.Replace(expr, $@"(?<![\w@]){Regex.Escape(oldParam)}(?!\w)", newAccessor.Replace("$", "$$"));
    }

    /// <summary>
    /// A profile method's assignment expression with its temporaries (<see cref="ElementVariable"/>,
    /// <see cref="EntryVariable"/>, chosen against the profile method's parameters) renamed to the ones the
    /// consuming method's parameters allow. A temporary never shares a name with a parameter of its method, and a
    /// member access (<c>.x</c>) isn't touched, so every other identifier with the name is the temporary. Only
    /// identifier tokens are renamed: string and character literals (a dictionary key "x") keep their contents.
    /// </summary>
    private static string RenameTemporaries(string expr, IMethodSymbol profileMethod, IMethodSymbol consumingMethod)
    {
        var profileParameters = profileMethod.Parameters.Select(p => p.Name).ToList();
        var consumingParameters = consumingMethod.Parameters.Select(p => p.Name).ToList();
        var renames = new Dictionary<string, string>();
        foreach (var preferred in new[] { "x", "__kvp" })
        {
            var profileName = TemporaryName(preferred, profileParameters);
            var consumingName = TemporaryName(preferred, consumingParameters);
            if (profileName != consumingName)
                renames[profileName] = consumingName;
        }
        if (renames.Count == 0)
            return expr;

        // Renamed simultaneously, so a temporary renamed to another's profile name isn't renamed twice
        var result = new StringBuilder(expr.Length);
        SyntaxToken previous = default;
        foreach (var token in SyntaxFactory.ParseTokens(expr))
        {
            if (token.IsKind(SyntaxKind.IdentifierToken) && !previous.IsKind(SyntaxKind.DotToken) &&
                renames.TryGetValue(token.Text, out var renamed))
                result.Append(token.LeadingTrivia.ToFullString()).Append(renamed).Append(token.TrailingTrivia.ToFullString());
            else
                result.Append(token.ToFullString());
            previous = token;
        }
        return result.ToString();
    }

    /// <summary>
    /// Returns a concrete Dictionary&lt;K,V&gt; name suitable for "new" expressions.
    /// When the type is IDictionary or IReadOnlyDictionary, maps to the concrete Dictionary&lt;K,V&gt;;
    /// otherwise delegates to <see cref="BuildShortTypeName"/>.
    /// </summary>
    private static string GetConcreteDictShortName(ITypeSymbol dictType, ITypeSymbol keyType, ITypeSymbol valType)
    {
        var def = (dictType as INamedTypeSymbol)?.OriginalDefinition.ToDisplayString();
        if (def == "System.Collections.Generic.IDictionary<TKey, TValue>" ||
            def == "System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>")
            return $"Dictionary<{GetCSharpKeyword(keyType)}, {GetCSharpKeyword(valType)}>";
        return BuildShortTypeName(dictType);
    }

    /// <summary>
    /// Determines the best constructor for the destination type and resolves parameter mappings.
    /// Selection priority: parameterless → single viable parameterized → error.
    /// Parameters are matched against source members using [ForgeMap] overrides where provided,
    /// with automatic nullable T → Nullable&lt;T&gt; handling. Emits diagnostics for constructor
    /// ambiguity, missing parameters, and type mismatches.
    /// </summary>
    /// <summary>
    /// Construction for a create method, from the shared <see cref="ForgeMatching.SelectConstructor"/> (the
    /// analyzer uses the same selection for its constructor-bound members). Reports FKF500–FKF503; any of them
    /// blocks generation.
    /// </summary>
    private static (ConstructionModel Construction, List<DiagnosticInfo> Diagnostics) DetermineConstruction(
        INamedTypeSymbol destType,
        Dictionary<string, CollectedMember> sourceMembers,
        IMethodSymbol forgeMethod,
        string srcParamName,
        INamedTypeSymbol sourceType,
        IReadOnlyList<TypeMapper>? mappers = null,
        HashSet<string>? usedMappers = null)
    {
        var diagnostics = new List<DiagnosticInfo>();
        var parameterless = new ConstructionModel(ConstructionKind.Parameterless, new List<ConstructorArgModel>());
        var selection = ForgeMatching.SelectConstructor(destType, sourceMembers, forgeMethod.ContainingAssembly, mappers);

        switch (selection.Outcome)
        {
            case ConstructionOutcome.Parameterless:
                return (parameterless, diagnostics);

            case ConstructionOutcome.Parameterized:
                var args = new List<ConstructorArgModel>();
                foreach (var binding in selection.Bindings)
                {
                    var accessor = $"{srcParamName}.{binding.Source.Name}";
                    if (binding.Kind == ConstructorArgumentKind.Direct)
                    {
                        args.Add(new ConstructorArgModel(binding.Parameter.Name, accessor, expressionAssignment: accessor));
                    }
                    else if (binding.Kind == ConstructorArgumentKind.Mapper)
                    {
                        // Generic forge method: the mapper parameter converts the argument (no expression form —
                        // generic forge methods don't generate expression properties)
                        usedMappers?.Add(binding.Mapper!.Name);
                        args.Add(new ConstructorArgModel(binding.Parameter.Name,
                            BuildMapperCall(binding.Mapper!.Name, accessor, binding.Source.Type, "default!")));
                    }
                    else
                    {
                        // T? → T: [ForgeMap(DefaultValue)] on the source member supplies the fallback
                        var defaultVal = GetForgeDefaultValue(binding.Source.Symbol);
                        if (defaultVal != null)
                        {
                            var expr = $"{accessor} ?? {defaultVal}";
                            args.Add(new ConstructorArgModel(binding.Parameter.Name, expr, expressionAssignment: expr));
                        }
                        else
                        {
                            args.Add(new ConstructorArgModel(binding.Parameter.Name, $"{accessor}.Value",
                                expressionAssignment: $"{accessor}.GetValueOrDefault()"));
                        }
                    }
                }
                return (new ConstructionModel(ConstructionKind.Parameterized, args), diagnostics);

            case ConstructionOutcome.NotInstantiable:
                string kind = destType.IsStatic ? "a static class"
                    : destType.TypeKind == TypeKind.Interface ? "an interface"
                    : "abstract";
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.DestinationTypeNotInstantiable,
                    GetSafeLocation(forgeMethod),
                    destType.Name,
                    kind));
                break;

            case ConstructionOutcome.Ambiguous:
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.ConstructorAmbiguity,
                    GetSafeLocation(forgeMethod),
                    destType.Name));
                break;

            case ConstructionOutcome.Unsatisfied when selection.MissingParameters != null:
                foreach (var param in selection.MissingParameters)
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.MissingConstructorParameter,
                        GetSafeLocation(forgeMethod),
                        param.Name,
                        destType.Name,
                        sourceType.Name));
                }
                break;

            default: // NoAccessibleConstructor, or Unsatisfied with several candidate constructors
                diagnostics.Add(DiagnosticInfo.Create(
                    ForgeDiagnostics.NoViableConstructor,
                    GetSafeLocation(forgeMethod),
                    destType.Name,
                    sourceType.Name));
                break;
        }

        return (parameterless, diagnostics);
    }

    // ─── Source Generation ────────────────────────────────────────────────────

    private static string GenerateSource(ForgeClassModel model, System.Threading.CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("#pragma warning disable");
        sb.AppendLine();
        sb.AppendLine("using System;");
        sb.AppendLine("using System.CodeDom.Compiler;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("using System.Collections.Immutable;");
        sb.AppendLine("using System.Diagnostics;");
        sb.AppendLine("using System.Linq;");
        if (model.Methods.Any(m => m.GenerateExpression))
            sb.AppendLine("using System.Linq.Expressions;");
        // The forge class file's usings plus namespaces of the types the generated code names
        foreach (var u in model.FileUsings)
            sb.AppendLine(u);
        sb.AppendLine();

        bool hasNamespace = !string.IsNullOrEmpty(model.Namespace);
        if (hasNamespace)
        {
            sb.AppendLine($"namespace {model.Namespace}");
            sb.AppendLine("{");
            foreach (var u in model.NamespaceUsings)
                sb.AppendLine("    " + u);
        }

        // Base indent: "    " when inside a namespace, "" otherwise
        var baseIndent = hasNamespace ? "    " : "";

        // Emit containing type declarations (for nested classes)
        foreach (var containingType in model.ContainingTypes)
        {
            sb.AppendLine($"{baseIndent}partial {containingType.Keyword} {containingType.Name}");
            sb.AppendLine($"{baseIndent}{{");
            baseIndent += "    ";
        }

        sb.AppendLine($"{baseIndent}{model.Accessibility} static partial class {model.ClassName}");
        sb.AppendLine($"{baseIndent}{{");

        var methodIndent = baseIndent + "    ";
        foreach (var method in model.Methods)
        {
            ct.ThrowIfCancellationRequested();
            GenerateMethodBody(sb, method, indent: methodIndent);
        }

        sb.AppendLine($"{baseIndent}}}");

        // Generate extension methods if enabled (and not in a nested class)
        if (model.GenerateExtensionMethods && model.ContainingTypes.Count == 0)
        {
            sb.AppendLine();
            sb.AppendLine($"{baseIndent}/// <summary>Extension method forwarders for <see cref=\"{model.ClassName}\"/>. Auto-generated by FreakyKit.Forge.</summary>");
            sb.AppendLine($"{baseIndent}public static class {model.ClassName}Extensions");
            sb.AppendLine($"{baseIndent}{{");

            foreach (var method in model.Methods)
            {
                ct.ThrowIfCancellationRequested();
                // Skip extension method generation for private methods — extension methods must be public
                if (method.Accessibility != "private")
                {
                    GenerateExtensionMethod(sb, method, model.ClassName, indent: methodIndent);
                }
            }

            sb.AppendLine($"{baseIndent}}}");
        }

        // Close containing type declarations (innermost first)
        for (int i = model.ContainingTypes.Count - 1; i >= 0; i--)
        {
            baseIndent = baseIndent.Substring(4);
            sb.AppendLine($"{baseIndent}}}");
        }

        if (hasNamespace)
        {
            sb.AppendLine("}");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Generates the partial method implementation body. Handles three method kinds:
    /// CollectionProject (single LINQ expression), DictionaryProject (foreach-based transformation),
    /// and Create/Update (member assignments with constructor initialization). Includes XML doc,
    /// [GeneratedCode], [DebuggerStepThrough] attributes, and #line directives for debugging.
    /// </summary>
    private static void GenerateMethodBody(StringBuilder sb, ForgeMethodModel method, string indent)
    {
        if (method.MethodKind == ForgeMethodKind.PolymorphicDispatch)
        {
            sb.AppendLine($"{indent}/// <summary>Dispatches <paramref name=\"{method.SourceParameterName}\"/> to the appropriate forge method based on runtime type. Auto-generated by FreakyKit.Forge.</summary>");
            sb.AppendLine($"{indent}[GeneratedCode(\"FreakyKit.Forge.Generator\", \"1.0.0\")]");
            sb.AppendLine($"{indent}[DebuggerStepThrough]");
            if (!string.IsNullOrEmpty(method.SourceFilePath) && method.SourceLineNumber > 0)
                sb.AppendLine($"{indent}#line {method.SourceLineNumber} \"{method.SourceFilePath?.Replace("\\", "\\\\")}\"");
            sb.AppendLine($"{indent}{CreateSignature(method)}");
            sb.AppendLine($"{indent}#line default");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}    if ({method.SourceParameterName} is null) throw new ArgumentNullException(nameof({method.SourceParameterName}));");
            sb.AppendLine($"{indent}    return {method.SourceParameterName} switch");
            sb.AppendLine($"{indent}    {{");
            for (int i = 0; i < method.PolymorphicMappings.Count; i++)
            {
                var mapping = method.PolymorphicMappings[i];
                var varName = $"__p{i}";
                sb.AppendLine($"{indent}        {mapping.DerivedSourceTypeFqn} {varName} => {mapping.MethodName}({varName}),");
            }
            sb.AppendLine($"{indent}        _ => throw new InvalidOperationException(\"No polymorphic mapping for \" + {method.SourceParameterName}.GetType()),");
            sb.AppendLine($"{indent}    }};");
            sb.AppendLine($"{indent}}}");
            sb.AppendLine();
            return;
        }

        if (method.MethodKind == ForgeMethodKind.CollectionProject)
        {
            sb.AppendLine($"{indent}/// <summary>Projects each element of <paramref name=\"{method.SourceParameterName}\"/> to {DocTypeReference(method.DestTypeShortName)}. Auto-generated by FreakyKit.Forge.</summary>");
            sb.AppendLine($"{indent}[GeneratedCode(\"FreakyKit.Forge.Generator\", \"1.0.0\")]");
            sb.AppendLine($"{indent}[DebuggerStepThrough]");
            if (!string.IsNullOrEmpty(method.SourceFilePath) && method.SourceLineNumber > 0)
                sb.AppendLine($"{indent}#line {method.SourceLineNumber} \"{method.SourceFilePath?.Replace("\\", "\\\\")}\"");
            sb.AppendLine($"{indent}{CreateSignature(method)}");
            sb.AppendLine($"{indent}#line default");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}    return {method.CollectionProjectExpression};");
            sb.AppendLine($"{indent}}}");
            sb.AppendLine();
            return;
        }

        if (method.MethodKind == ForgeMethodKind.DictionaryProject)
        {
            sb.AppendLine($"{indent}/// <summary>Projects each value of <paramref name=\"{method.SourceParameterName}\"/> to {DocTypeReference(method.DestTypeShortName)}. Auto-generated by FreakyKit.Forge.</summary>");
            sb.AppendLine($"{indent}[GeneratedCode(\"FreakyKit.Forge.Generator\", \"1.0.0\")]");
            sb.AppendLine($"{indent}[DebuggerStepThrough]");
            if (!string.IsNullOrEmpty(method.SourceFilePath) && method.SourceLineNumber > 0)
                sb.AppendLine($"{indent}#line {method.SourceLineNumber} \"{method.SourceFilePath?.Replace("\\", "\\\\")}\"");
            sb.AppendLine($"{indent}{CreateSignature(method)}");
            sb.AppendLine($"{indent}#line default");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}    if ({method.SourceParameterName} == null) return null;");
            var valueTransform = method.CollectionProjectExpression;
            var concreteDictType = method.ConcreteDictInstantiationName ?? method.DestTypeShortName;
            if (string.IsNullOrEmpty(valueTransform))
            {
                sb.AppendLine($"{indent}    return new {concreteDictType}({method.SourceParameterName});");
            }
            else
            {
                // Same name the value transform was extracted with: "__kvp" unless a parameter has it
                var entry = TemporaryName("__kvp", new[] { method.SourceParameterName }
                    .Concat(method.ExtraArguments.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(a => a.Trim())));
                sb.AppendLine($"{indent}    var __result = new {concreteDictType}({method.SourceParameterName}.Count);");
                sb.AppendLine($"{indent}    foreach (var {entry} in {method.SourceParameterName})");
                sb.AppendLine($"{indent}        __result[{entry}.Key] = {valueTransform};");
                sb.AppendLine($"{indent}    return __result;");
            }
            sb.AppendLine($"{indent}}}");
            sb.AppendLine();
            return;
        }

        if (method.MethodKind == ForgeMethodKind.DictionaryToObject)
        {
            sb.AppendLine($"{indent}/// <summary>Converts a dictionary to {DocTypeReference(method.DestTypeShortName)}. Auto-generated by FreakyKit.Forge.</summary>");
            sb.AppendLine($"{indent}[GeneratedCode(\"FreakyKit.Forge.Generator\", \"1.0.0\")]");
            sb.AppendLine($"{indent}[DebuggerStepThrough]");
            if (!string.IsNullOrEmpty(method.SourceFilePath) && method.SourceLineNumber > 0)
                sb.AppendLine($"{indent}#line {method.SourceLineNumber} \"{method.SourceFilePath?.Replace("\\", "\\\\")}\"");
            sb.AppendLine($"{indent}{CreateSignature(method)}");
            sb.AppendLine($"{indent}#line default");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}    if ({method.SourceParameterName} == null) return null;");
            sb.AppendLine($"{indent}    var __result = new {method.DestTypeShortName}();");

            // For each assignment (destination member), generate dict lookup code
            var isStringDict = method.DictValueType == "string" || method.DictValueType == "System.String";
            foreach (var assignment in method.Assignments)
            {
                var dictKey = ApplyKeyCase(assignment.DestMemberName, method.DictKeyCasingPolicy);
                var varName = $"__val_{assignment.DestMemberName}";
                var keyCasing = method.DictKeyCasingPolicy;
                var missingKeyPolicy = method.DictMissingKeyPolicy;
                var propType = assignment.SourceMemberType;

                // For string dicts, try to parse; for object dicts, cast
                string assignExpr;
                if (isStringDict && !string.IsNullOrEmpty(propType) && propType != "string" && propType != "System.String")
                {
                    // Try to generate parse expression
                    var parseExpr = GenerateParseExpression(propType, varName);
                    assignExpr = parseExpr ?? varName; // Fallback to direct assignment if no parser
                }
                else
                {
                    // Object dict or string type - use cast
                    assignExpr = !string.IsNullOrEmpty(propType)
                        ? $"({propType}){varName}"
                        : varName;
                }

                if (keyCasing == 0) // Exact
                {
                    // Exact match: TryGetValue with exact key
                    if (missingKeyPolicy == 0) // Throw
                    {
                        // Throw if key not found
                        sb.AppendLine($"{indent}    if (!{method.SourceParameterName}.TryGetValue(\"{dictKey}\", out var {varName}))");
                        sb.AppendLine($"{indent}        throw new KeyNotFoundException(\"{dictKey}\");");
                        sb.AppendLine($"{indent}    __result.{assignment.DestMemberName} = {assignExpr};");
                    }
                    else if (missingKeyPolicy == 1) // UseDefault
                    {
                        // Use default if key not found
                        sb.AppendLine($"{indent}    if ({method.SourceParameterName}.TryGetValue(\"{dictKey}\", out var {varName}))");
                        sb.AppendLine($"{indent}        __result.{assignment.DestMemberName} = {assignExpr};");
                        // else: leave at default (already initialized)
                    }
                    else if (missingKeyPolicy == 2) // Skip
                    {
                        // Skip if key not found (same as UseDefault for Exact match)
                        sb.AppendLine($"{indent}    if ({method.SourceParameterName}.TryGetValue(\"{dictKey}\", out var {varName}))");
                        sb.AppendLine($"{indent}        __result.{assignment.DestMemberName} = {assignExpr};");
                    }
                    else if (missingKeyPolicy == 3) // ReturnNull
                    {
                        // Assign null if key not found (or use default if non-nullable)
                        var isNullable = propType?.EndsWith("?") == true || propType == "object";
                        if (isNullable)
                        {
                            sb.AppendLine($"{indent}    __result.{assignment.DestMemberName} = {method.SourceParameterName}.TryGetValue(\"{dictKey}\", out var {varName}) ? {assignExpr} : null;");
                        }
                        else
                        {
                            // For non-nullable, use default
                            sb.AppendLine($"{indent}    if ({method.SourceParameterName}.TryGetValue(\"{dictKey}\", out var {varName}))");
                            sb.AppendLine($"{indent}        __result.{assignment.DestMemberName} = {assignExpr};");
                        }
                    }
                }
                else // IgnoreCase, CamelCase, or SnakeCase
                {
                    // Case-insensitive or transformed key matching
                    sb.AppendLine($"{indent}    var __key_{assignment.DestMemberName} = {method.SourceParameterName}.Keys.FirstOrDefault(k => string.Equals(k, \"{dictKey}\", StringComparison.OrdinalIgnoreCase));");

                    if (missingKeyPolicy == 0) // Throw
                    {
                        sb.AppendLine($"{indent}    if (__key_{assignment.DestMemberName} == null)");
                        sb.AppendLine($"{indent}        throw new KeyNotFoundException(\"{dictKey}\");");
                        sb.AppendLine($"{indent}    {method.SourceParameterName}.TryGetValue(__key_{assignment.DestMemberName}, out var {varName});");
                        sb.AppendLine($"{indent}    __result.{assignment.DestMemberName} = {assignExpr};");
                    }
                    else if (missingKeyPolicy == 1 || missingKeyPolicy == 2) // UseDefault or Skip
                    {
                        sb.AppendLine($"{indent}    if (__key_{assignment.DestMemberName} != null && {method.SourceParameterName}.TryGetValue(__key_{assignment.DestMemberName}, out var {varName}))");
                        sb.AppendLine($"{indent}        __result.{assignment.DestMemberName} = {assignExpr};");
                    }
                    else if (missingKeyPolicy == 3) // ReturnNull
                    {
                        var isNullable = propType?.EndsWith("?") == true || propType == "object";
                        if (isNullable)
                        {
                            sb.AppendLine($"{indent}    if (__key_{assignment.DestMemberName} != null && {method.SourceParameterName}.TryGetValue(__key_{assignment.DestMemberName}, out var {varName}))");
                            sb.AppendLine($"{indent}        __result.{assignment.DestMemberName} = {assignExpr};");
                            sb.AppendLine($"{indent}    else");
                            sb.AppendLine($"{indent}        __result.{assignment.DestMemberName} = null;");
                        }
                        else
                        {
                            sb.AppendLine($"{indent}    if (__key_{assignment.DestMemberName} != null && {method.SourceParameterName}.TryGetValue(__key_{assignment.DestMemberName}, out var {varName}))");
                            sb.AppendLine($"{indent}        __result.{assignment.DestMemberName} = {assignExpr};");
                        }
                    }
                }
            }

            sb.AppendLine($"{indent}    return __result;");
            sb.AppendLine($"{indent}}}");
            sb.AppendLine();
            return;
        }

        if (method.MethodKind == ForgeMethodKind.ObjectToDictionary)
        {
            sb.AppendLine($"{indent}/// <summary>Converts <paramref name=\"{method.SourceParameterName}\"/> to a dictionary. Auto-generated by FreakyKit.Forge.</summary>");
            sb.AppendLine($"{indent}[GeneratedCode(\"FreakyKit.Forge.Generator\", \"1.0.0\")]");
            sb.AppendLine($"{indent}[DebuggerStepThrough]");
            if (!string.IsNullOrEmpty(method.SourceFilePath) && method.SourceLineNumber > 0)
                sb.AppendLine($"{indent}#line {method.SourceLineNumber} \"{method.SourceFilePath?.Replace("\\", "\\\\")}\"");
            sb.AppendLine($"{indent}{CreateSignature(method)}");
            sb.AppendLine($"{indent}#line default");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}    if ({method.SourceParameterName} == null) return null;");
            sb.AppendLine($"{indent}    var __result = new {method.DestTypeShortName}();");

            // For each source member, add it to the dictionary
            foreach (var assignment in method.Assignments)
            {
                var dictKey = ApplyKeyCase(assignment.DestMemberName, method.DictKeyCasingPolicy);
                var nullValuePolicy = method.DictNullValuePolicy;

                if (nullValuePolicy == 0) // Include
                {
                    // Always include, even null
                    sb.AppendLine($"{indent}    __result[\"{dictKey}\"] = {assignment.SourceExpression};");
                }
                else if (nullValuePolicy == 1) // Skip
                {
                    // Skip if null
                    sb.AppendLine($"{indent}    var __val_{assignment.DestMemberName} = {assignment.SourceExpression};");
                    sb.AppendLine($"{indent}    if (__val_{assignment.DestMemberName} != null)");
                    sb.AppendLine($"{indent}        __result[\"{dictKey}\"] = __val_{assignment.DestMemberName};");
                }
            }

            sb.AppendLine($"{indent}    return __result;");
            sb.AppendLine($"{indent}}}");
            sb.AppendLine();
            return;
        }

        // XML doc comment
        if (method.MethodKind == ForgeMethodKind.Update)
            sb.AppendLine($"{indent}/// <summary>Updates <paramref name=\"{method.DestParameterName}\"/> from <paramref name=\"{method.SourceParameterName}\"/>. Auto-generated by FreakyKit.Forge.</summary>");
        else
            sb.AppendLine($"{indent}/// <summary>Maps {DocTypeReference(method.SourceTypeShortName)} to {DocTypeReference(method.DestTypeShortName)}. Auto-generated by FreakyKit.Forge.</summary>");

        // Attributes
        sb.AppendLine($"{indent}[GeneratedCode(\"FreakyKit.Forge.Generator\", \"1.0.0\")]");
        sb.AppendLine($"{indent}[DebuggerStepThrough]");

        // #line directive
        if (!string.IsNullOrEmpty(method.SourceFilePath) && method.SourceLineNumber > 0)
            sb.AppendLine($"{indent}#line {method.SourceLineNumber} \"{method.SourceFilePath?.Replace("\\", "\\\\")}\"");

        if (method.MethodKind == ForgeMethodKind.Update)
        {
            // Update method: void return, 2 parameters (source, dest)
            sb.AppendLine($"{indent}{method.Accessibility} static partial void {method.MethodName}{method.TypeParameterList}({method.SourceTypeShortName} {method.SourceParameterName}, {method.DestTypeShortName} {method.DestParameterName}{method.ExtraParameters}){method.ConstraintClauses}");
            sb.AppendLine($"{indent}#line default");
            sb.AppendLine($"{indent}{{");

            // Before hook
            if (method.BeforeHookName != null)
                sb.AppendLine($"{indent}    {method.BeforeHookName}({method.SourceParameterName});");

            // Property assignments — assign to the dest parameter directly
            foreach (var assignment in method.Assignments)
            {
                string condition = "";

                if (assignment.IgnoreIfNull && assignment.NullCheckExpression != null)
                {
                    condition = $"{assignment.NullCheckExpression} != null";
                }

                if (assignment.IgnoreIfDefault && assignment.SourceMemberType != null)
                {
                    var srcAccessor = $"{method.SourceParameterName}.{assignment.SourceMemberName}";
                    var defaultCheck = $"!EqualityComparer<{assignment.SourceMemberType}>.Default.Equals({srcAccessor}, default)";
                    condition = condition != "" ? $"{condition} && {defaultCheck}" : defaultCheck;
                }

                if (assignment.ConditionMethodName != null)
                {
                    var methodCall = $"{assignment.ConditionMethodName}({ConditionArgument(assignment, method)})";
                    condition = condition != "" ? $"{condition} && {methodCall}" : methodCall;
                }

                if (condition != "")
                {
                    sb.AppendLine($"{indent}    if ({condition}) {method.DestParameterName}.{assignment.DestMemberName} = {assignment.SourceExpression};");
                }
                else
                {
                    sb.AppendLine($"{indent}    {method.DestParameterName}.{assignment.DestMemberName} = {assignment.SourceExpression};");
                }
            }

            // After hook
            if (method.AfterHookName != null)
                sb.AppendLine($"{indent}    {method.AfterHookName}({method.SourceParameterName}, {method.DestParameterName});");

            sb.AppendLine($"{indent}}}");
            sb.AppendLine();
        }
        else
        {
            // Create method: non-void return, 1 parameter
            // Use short names: the generated file is placed in the same namespace as the forge class,
            // so both source and dest types are accessible by their unqualified names.

            sb.AppendLine($"{indent}{CreateSignature(method)}");
            sb.AppendLine($"{indent}#line default");
            sb.AppendLine($"{indent}{{");

            // Before hook
            if (method.BeforeHookName != null)
                sb.AppendLine($"{indent}    {method.BeforeHookName}({method.SourceParameterName});");

            // Separate init-only assignments (must go in object initializer) from regular assignments.
            // IgnoreIfNull/IgnoreIfDefault/Condition are rejected on init-only members at extraction
            // time (FKF316), so no init-only assignment here carries a guard.
            var initOnlyAssignments = method.Assignments.Where(a => a.IsInitOnly).ToList();
            var regularAssignments = method.Assignments.Where(a => !a.IsInitOnly).ToList();

            // Construction with optional object initializer for init-only properties
            string ctorArgs = "";
            if (method.Construction.Kind == ConstructionKind.Parameterized)
                ctorArgs = string.Join(", ", method.Construction.ConstructorArgs.Select(a => a.SourceExpression));

            if (initOnlyAssignments.Count > 0)
            {
                // Object initializer syntax: new Dest(args) { InitProp = expr, ... };
                sb.Append($"{indent}    var __result = new {method.DestTypeShortName}({ctorArgs})");
                sb.AppendLine();
                sb.AppendLine($"{indent}    {{");
                for (int i = 0; i < initOnlyAssignments.Count; i++)
                {
                    var a = initOnlyAssignments[i];
                    var comma = i < initOnlyAssignments.Count - 1 ? "," : "";
                    sb.AppendLine($"{indent}        {a.DestMemberName} = {a.SourceExpression}{comma}");
                }
                sb.AppendLine($"{indent}    }};");
            }
            else if (method.Construction.Kind == ConstructionKind.Parameterless)
            {
                sb.AppendLine($"{indent}    var __result = new {method.DestTypeShortName}();");
            }
            else if (method.Construction.Kind == ConstructionKind.Parameterized)
            {
                sb.AppendLine($"{indent}    var __result = new {method.DestTypeShortName}({ctorArgs});");
            }

            // Regular property assignments (non-init-only)
            foreach (var assignment in regularAssignments)
            {
                string condition = "";

                if (assignment.IgnoreIfNull && assignment.NullCheckExpression != null)
                {
                    condition = $"{assignment.NullCheckExpression} != null";
                }

                if (assignment.IgnoreIfDefault && assignment.SourceMemberType != null)
                {
                    var srcAccessor = $"{method.SourceParameterName}.{assignment.SourceMemberName}";
                    var defaultCheck = $"!EqualityComparer<{assignment.SourceMemberType}>.Default.Equals({srcAccessor}, default)";
                    condition = condition != "" ? $"{condition} && {defaultCheck}" : defaultCheck;
                }

                if (assignment.ConditionMethodName != null)
                {
                    var methodCall = $"{assignment.ConditionMethodName}({ConditionArgument(assignment, method)})";
                    condition = condition != "" ? $"{condition} && {methodCall}" : methodCall;
                }

                if (condition != "")
                {
                    sb.AppendLine($"{indent}    if ({condition}) __result.{assignment.DestMemberName} = {assignment.SourceExpression};");
                }
                else
                {
                    sb.AppendLine($"{indent}    __result.{assignment.DestMemberName} = {assignment.SourceExpression};");
                }
            }

            // After hook
            if (method.AfterHookName != null)
                sb.AppendLine($"{indent}    {method.AfterHookName}({method.SourceParameterName}, __result);");

            sb.AppendLine($"{indent}    return __result;");
            sb.AppendLine($"{indent}}}");
            sb.AppendLine();

            // Expression projection property (Phase 1: parameterless ctor + same-type assignments only)
            if (method.GenerateExpression)
                GenerateExpressionProperty(sb, method, indent);
        }
    }

    /// <summary>
    /// Emits a static <c>Expression&lt;Func&lt;TSrc, TDest&gt;&gt;</c> property alongside the imperative
    /// method body. Supports parameterless and parameterized constructors. Members without a
    /// translatable <see cref="MemberAssignmentModel.ExpressionAssignment"/> are silently omitted;
    /// the property is suppressed entirely when construction cannot be expressed translatably or when
    /// no members qualify (and there are no constructor args).
    /// </summary>
    /// <summary>
    /// True when a create method's expression property would be <c>new Dest()</c> with nothing mapped:
    /// parameterless construction and no translatable, non-constructor member assignments.
    /// Shared by codegen (suppression) and extraction (FKF514) so the two cannot drift.
    /// </summary>
    private static bool IsEmptyParameterlessExpression(ForgeMethodModel method)
    {
        if (method.Construction.Kind != ConstructionKind.Parameterless) return false;
        var ctorParamNames = new HashSet<string>(
            method.Construction.ConstructorArgs.Select(a => a.ParameterName.ToLowerInvariant()));
        return !method.Assignments.Any(a =>
            a.ExpressionAssignment != null && !ctorParamNames.Contains(a.DestMemberName.ToLowerInvariant()));
    }

    /// <summary>
    /// FKF514: report every method with GenerateExpression = true whose expression property will not be
    /// generated. Update methods (FKF504) and polymorphic dispatch (FKF805) have their own diagnostics.
    /// </summary>
    private static void ReportSkippedExpressionProperties(
        List<ForgeMethodModel> methodModels,
        List<IMethodSymbol> methodSymbols,
        List<DiagnosticInfo> diagnostics)
    {
        for (int i = 0; i < methodModels.Count && i < methodSymbols.Count; i++)
        {
            var model = methodModels[i];
            var symbol = methodSymbols[i];
            var attr = GetForgeAttribute(symbol);
            if (attr == null || !GetBoolNamedArg(attr, "GenerateExpression")) continue;

            string? reason = model.MethodKind switch
            {
                ForgeMethodKind.CollectionProject => "collection projection methods do not support expression properties; generate the expression on the element method and use .Select(ElementExpression) instead",
                ForgeMethodKind.DictionaryProject or ForgeMethodKind.DictionaryToObject or ForgeMethodKind.ObjectToDictionary
                    => "dictionary mapping methods do not support expression properties",
                ForgeMethodKind.Create when model.GenerateExpression && IsEmptyParameterlessExpression(model)
                    => "no member could be expressed in an expression tree (see FKF506), so the projection would be empty",
                _ => null
            };
            if (reason == null) continue;

            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.ExpressionPropertyNotGenerated,
                GetSafeLocation(symbol),
                model.MethodName,
                reason));
        }
    }

    private static void GenerateExpressionProperty(StringBuilder sb, ForgeMethodModel method, string indent)
    {
        // Update methods can never produce an expression (no return value).
        if (method.MethodKind != ForgeMethodKind.Create)
            return;

        // Parameterized constructors are translatable only if every arg has a translatable form.
        // If any constructor arg lacks ExpressionAssignment, suppress the expression property
        // (we can't partially construct). Currently unreachable: both ConstructorArgModel sites in
        // DetermineConstruction always set expressionAssignment. If a new ctor-arg path can leave it
        // null, report it at extraction time (see ReportSkippedExpressionProperties / FKF514).
        string ctorArgs = "";
        if (method.Construction.Kind == ConstructionKind.Parameterized)
        {
            if (method.Construction.ConstructorArgs.Any(a => a.ExpressionAssignment == null))
                return;
            ctorArgs = string.Join(", ", method.Construction.ConstructorArgs.Select(a => a.ExpressionAssignment));
        }
        else if (method.Construction.Kind != ConstructionKind.Parameterless)
        {
            // Defensive: any other construction kind (e.g. ConstructionKind.None for update methods)
            // is not expressible.
            return;
        }

        // Property assignments that ARE expression-translatable
        var emittable = method.Assignments
            .Where(a => a.ExpressionAssignment != null)
            .ToList();

        // Property assignments used as constructor args are not re-emitted in the initializer
        // (matches the imperative behavior).
        var ctorParamNames = new HashSet<string>(
            method.Construction.ConstructorArgs.Select(a => a.ParameterName.ToLowerInvariant()));
        emittable = emittable.Where(a => !ctorParamNames.Contains(a.DestMemberName.ToLowerInvariant())).ToList();

        // Parameterless construction with no translatable members would project an empty object —
        // suppress it. FKF514 is reported for this case by ReportSkippedExpressionProperties.
        if (IsEmptyParameterlessExpression(method))
            return;

        sb.AppendLine($"{indent}/// <summary>Expression-tree projection of <see cref=\"{method.MethodName}\"/>, usable with <c>IQueryable.Select</c>. Auto-generated by FreakyKit.Forge.</summary>");
        sb.AppendLine($"{indent}[GeneratedCode(\"FreakyKit.Forge.Generator\", \"1.0.0\")]");
        sb.AppendLine($"{indent}{method.Accessibility} static Expression<Func<{method.SourceTypeShortName}, {method.DestTypeShortName}>> {method.ExpressionPropertyName} {{ get; }} =");
        if (emittable.Count == 0)
        {
            // Parameterized ctor with no extra property assignments — single-line form
            sb.AppendLine($"{indent}    {method.SourceParameterName} => new {method.DestTypeShortName}({ctorArgs});");
        }
        else
        {
            sb.AppendLine($"{indent}    {method.SourceParameterName} => new {method.DestTypeShortName}({ctorArgs})");
            sb.AppendLine($"{indent}    {{");
            for (int i = 0; i < emittable.Count; i++)
            {
                var a = emittable[i];
                var comma = i < emittable.Count - 1 ? "," : "";
                sb.AppendLine($"{indent}        {a.DestMemberName} = {a.ExpressionAssignment}{comma}");
            }
            sb.AppendLine($"{indent}    }};");
        }
        sb.AppendLine();
    }

    // ─── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Usings for the top of the generated file. The generated code refers to types by short name, so it
    /// must see the same namespaces the user's code does:
    /// <list type="bullet">
    /// <item>every compilation-unit <c>using</c> from the files declaring the forge class (non-global —
    /// global usings already apply), and</item>
    /// <item>the namespace of every type the generated code can name: forge method parameter/return types,
    /// their type arguments and element types, and the types of their members (used in nested-forge
    /// fallbacks and inlined expressions).</item>
    /// </list>
    /// </summary>
    private static IReadOnlyList<string> CollectFileUsings(
        INamedTypeSymbol forgeClass,
        IReadOnlyList<IMethodSymbol> methods,
        string forgeNamespace,
        System.Threading.CancellationToken ct)
    {
        var usings = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var syntaxRef in forgeClass.DeclaringSyntaxReferences)
        {
            if (syntaxRef.SyntaxTree.GetRoot(ct) is CompilationUnitSyntax unit)
            {
                foreach (var u in unit.Usings)
                {
                    if (u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword)) continue;
                    // Aliases are file-local: two files declaring the same partial class may each define
                    // `Local` differently, and merging both would be CS1537. Generated code names types
                    // through their symbols, never through an alias, so aliases aren't needed.
                    if (u.Alias != null) continue;
                    usings.Add(u.WithoutTrivia().ToString());
                }
            }
        }

        var namespaces = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var method in methods)
        {
            foreach (var p in method.Parameters)
                CollectTypeNamespaces(p.Type, namespaces, visited, includeMembers: true);
            CollectTypeNamespaces(method.ReturnType, namespaces, visited, includeMembers: true);
        }
        foreach (var n in namespaces)
        {
            if (n.Length == 0 || n == forgeNamespace) continue;
            usings.Add($"using {n};");
        }

        // Already emitted by the generated file's fixed header
        usings.ExceptWith(DefaultGeneratedUsings);
        return usings.ToList();
    }

    private static readonly string[] DefaultGeneratedUsings =
    {
        "using System;", "using System.CodeDom.Compiler;", "using System.Collections.Generic;",
        "using System.Collections.Immutable;", "using System.Diagnostics;", "using System.Linq;",
        "using System.Linq.Expressions;",
    };

    private static void CollectTypeNamespaces(ITypeSymbol type, HashSet<string> namespaces, HashSet<ITypeSymbol> visited, bool includeMembers)
    {
        if (!visited.Add(type)) return;

        switch (type)
        {
            case IArrayTypeSymbol array:
                CollectTypeNamespaces(array.ElementType, namespaces, visited, includeMembers);
                return;
            case INamedTypeSymbol named:
                if (named.ContainingNamespace is { IsGlobalNamespace: false } ns)
                    namespaces.Add(ns.ToDisplayString());
                foreach (var arg in named.TypeArguments)
                    CollectTypeNamespaces(arg, namespaces, visited, includeMembers);
                if (includeMembers && named.SpecialType == SpecialType.None && named.TypeKind is TypeKind.Class or TypeKind.Struct)
                {
                    foreach (var member in named.GetMembers())
                    {
                        var memberType = member switch
                        {
                            IPropertySymbol prop when !prop.IsStatic && !prop.IsIndexer => prop.Type,
                            IFieldSymbol field when !field.IsStatic && !field.IsImplicitlyDeclared => field.Type,
                            _ => null
                        };
                        if (memberType != null)
                            CollectTypeNamespaces(memberType, namespaces, visited, includeMembers: false);
                    }
                }
                return;
        }
    }

    /// <summary>
    /// <c>using</c> directives declared inside the namespace block(s) that contain the forge class.
    /// Aliases are skipped for the same reason as in <see cref="CollectFileUsings"/>.
    /// </summary>
    private static IReadOnlyList<string> CollectNamespaceUsings(INamedTypeSymbol forgeClass, System.Threading.CancellationToken ct)
    {
        var usings = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var syntaxRef in forgeClass.DeclaringSyntaxReferences)
        {
            foreach (var ns in syntaxRef.GetSyntax(ct).Ancestors().OfType<BaseNamespaceDeclarationSyntax>())
                foreach (var u in ns.Usings)
                    if (u.Alias == null)
                        usings.Add(u.WithoutTrivia().ToString());
        }
        return usings.ToList();
    }

    // ─── Type naming in generated code ──────────────────────────────────────

    private static readonly SymbolDisplayFormat QualifiedTypeFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.RemoveMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    /// <summary>
    /// TypeIdentity keys of types whose short name is ambiguous in the generated file of the forge class
    /// currently being extracted. Set by <see cref="ExtractForgeClass"/> for the duration of one class
    /// (each transform runs synchronously on one thread).
    /// </summary>
    [ThreadStatic] private static HashSet<string>? s_qualifiedTypeKeys;

    /// <summary>
    /// Whether generated code must name this type with its <c>global::</c>-qualified name: nested types
    /// (their short name never resolves from the generated file) and types whose short name is ambiguous
    /// in the generated file's scope.
    /// </summary>
    private static bool NeedsQualifiedName(INamedTypeSymbol type)
    {
        if (type.SpecialType != SpecialType.None) return false;
        if (type.ContainingType != null) return true;
        var keys = s_qualifiedTypeKeys;
        return keys != null && keys.Contains(TypeIdentity(type.OriginalDefinition));
    }

    /// <summary>
    /// Finds types the generated file can't name by their short name. The generated file imports the
    /// default namespaces, the forge file's usings, the namespaces of every referenced type, and sees the
    /// forge namespace and its parents. A referenced type's short name is ambiguous if another referenced
    /// type shares it, or if another accessible type with that name lives in any of those namespaces.
    /// (Using aliases aren't copied into the generated file, so they can't claim a name there.)
    /// </summary>
    private static HashSet<string> ComputeAmbiguousTypeKeys(
        INamedTypeSymbol forgeClass,
        IReadOnlyList<IMethodSymbol> methods,
        Microsoft.CodeAnalysis.Compilation compilation,
        System.Threading.CancellationToken ct)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);

        // Referenced types (same reach as the usings collection)
        var referenced = new List<INamedTypeSymbol>();
        var visited = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        void Collect(ITypeSymbol t, bool includeMembers)
        {
            if (!visited.Add(t)) return;
            if (t is IArrayTypeSymbol a) { Collect(a.ElementType, includeMembers); return; }
            if (t is not INamedTypeSymbol n) return;
            if (n.SpecialType == SpecialType.None) referenced.Add(n.OriginalDefinition);
            foreach (var arg in n.TypeArguments) Collect(arg, includeMembers);
            if (includeMembers && n.SpecialType == SpecialType.None && n.TypeKind is TypeKind.Class or TypeKind.Struct)
                foreach (var m in n.GetMembers())
                {
                    var mt = m switch
                    {
                        IPropertySymbol p when !p.IsStatic && !p.IsIndexer => p.Type,
                        IFieldSymbol f when !f.IsStatic && !f.IsImplicitlyDeclared => f.Type,
                        _ => null
                    };
                    if (mt != null) Collect(mt, includeMembers: false);
                }
        }
        foreach (var method in methods)
        {
            foreach (var p in method.Parameters) Collect(p.Type, includeMembers: true);
            Collect(method.ReturnType, includeMembers: true);
        }

        // Namespaces visible to the generated file
        var namespaces = new HashSet<INamespaceSymbol>(SymbolEqualityComparer.Default);
        foreach (var name in new[] { "System", "System.CodeDom.Compiler", "System.Collections.Generic", "System.Collections.Immutable", "System.Diagnostics", "System.Linq", "System.Linq.Expressions" })
        {
            INamespaceSymbol? ns = compilation.GlobalNamespace;
            foreach (var part in name.Split('.'))
                ns = ns?.GetNamespaceMembers().FirstOrDefault(x => x.Name == part);
            if (ns != null) namespaces.Add(ns);
        }
        for (var ns = forgeClass.ContainingNamespace; ns != null; ns = ns.ContainingNamespace)
            namespaces.Add(ns);
        foreach (var t in referenced)
            if (t.ContainingNamespace != null) namespaces.Add(t.ContainingNamespace);
        foreach (var syntaxRef in forgeClass.DeclaringSyntaxReferences)
        {
            var node = syntaxRef.GetSyntax(ct);
            var model = compilation.GetSemanticModel(syntaxRef.SyntaxTree);
            var usings = new List<UsingDirectiveSyntax>();
            if (syntaxRef.SyntaxTree.GetRoot(ct) is CompilationUnitSyntax unit) usings.AddRange(unit.Usings);
            foreach (var nsDecl in node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>()) usings.AddRange(nsDecl.Usings);
            foreach (var u in usings)
            {
                if (u.Alias != null) continue; // not copied into the generated file
                if (u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) || u.Name == null) continue;
                if (model.GetSymbolInfo(u.Name, ct).Symbol is INamespaceSymbol imported) namespaces.Add(imported);
            }
        }

        var forgeAssembly = forgeClass.ContainingAssembly;
        foreach (var t in referenced)
        {
            if (t.ContainingType != null) continue; // always qualified
            bool ambiguous = referenced.Any(o => o.Name == t.Name && o.Arity == t.Arity && !SymbolEqualityComparer.Default.Equals(o, t))
                || namespaces.Any(ns => ns.GetTypeMembers(t.Name, t.Arity).Any(o =>
                       !SymbolEqualityComparer.Default.Equals(o, t)
                       && (o.DeclaredAccessibility == Accessibility.Public
                           || SymbolEqualityComparer.Default.Equals(o.ContainingAssembly, forgeAssembly))));
            if (ambiguous) result.Add(TypeIdentity(t));
        }
        return result;
    }

    /// <summary>Type key for matching (ignores nullable reference annotations). See <see cref="ForgeMatching.TypeIdentity"/>.</summary>
    private static string TypeIdentity(ITypeSymbol type) => ForgeMatching.TypeIdentity(type);

    /// <summary>
    /// Resolves a type from its <c>ToDisplayString()</c> name (e.g. <c>Ns.Outer.Inner</c>).
    /// <see cref="Compilation.GetTypeByMetadataName"/> needs the metadata name, which separates nested
    /// types with <c>+</c> (<c>Ns.Outer+Inner</c>), so a display name of a nested type never resolves
    /// directly. This tries the name as-is first, then each namespace/containing-type split from the
    /// right. In valid C# only one split can exist (a namespace and a type cannot share a full name).
    /// </summary>
    private static INamedTypeSymbol? ResolveTypeByDisplayName(Compilation compilation, string displayName)
    {
        var direct = compilation.GetTypeByMetadataName(displayName);
        if (direct != null) return direct;

        var segments = displayName.Split('.');
        for (int namespaceSegments = segments.Length - 2; namespaceSegments >= 0; namespaceSegments--)
        {
            var ns = string.Join(".", segments, 0, namespaceSegments);
            var types = string.Join("+", segments, namespaceSegments, segments.Length - namespaceSegments);
            var candidate = compilation.GetTypeByMetadataName(ns.Length == 0 ? types : ns + "." + types);
            if (candidate != null) return candidate;
        }
        return null;
    }

    /// <summary>
    /// Returns true if the member is accessible from a static, non-derived context in the forge assembly.
    /// </summary>
    private static bool IsMemberAccessibleFromStaticContext(ISymbol member, IAssemblySymbol? forgeAssembly)
        => ForgeMatching.IsAccessibleFromForge(member, forgeAssembly);

    /// <summary>
    /// A member skipped by <see cref="CollectMembers"/> because the member itself is not
    /// accessible from the generated code (inaccessible getters/setters are FKF108/FKF107). Reported as FKF113 only when the other side of the
    /// mapping has a member with the same key, so unrelated private members produce no noise.
    /// </summary>
    private readonly struct InaccessibleMember
    {
        public InaccessibleMember(string key, string name, string reason)
        {
            Key = key;
            Name = name;
            Reason = reason;
        }

        public string Key { get; }
        public string Name { get; }
        public string Reason { get; }
    }

    private static string DescribeAccessibility(ISymbol symbol, IAssemblySymbol? forgeAssembly)
    {
        return symbol.DeclaredAccessibility switch
        {
            Accessibility.Private => "private",
            Accessibility.Protected => "protected",
            Accessibility.ProtectedAndInternal => "private protected",
            Accessibility.Internal or Accessibility.ProtectedOrInternal => "internal to another assembly",
            _ => symbol.DeclaredAccessibility.ToString().ToLowerInvariant()
        };
    }

    /// <summary>
    /// Member map for one side of a mapping, from the shared <see cref="ForgeMatching.CollectMembers"/>
    /// (the analyzer reads the same decisions). Destination properties with an inaccessible setter are
    /// collected; the member decision classifies them read-only. With <paramref name="diagnostics"/>, reports FKF105
    /// and FKF400 for members declared on the type itself; with <paramref name="inaccessible"/>, records
    /// members generated code can't reach, for FKF113.
    /// </summary>
    private static Dictionary<string, CollectedMember> CollectMembers(
        INamedTypeSymbol type,
        bool includeFields,
        IMethodSymbol? forgeMethod,
        List<DiagnosticInfo>? diagnostics,
        bool isSourceSide = true,
        IAssemblySymbol? forgeAssembly = null,
        List<InaccessibleMember>? inaccessible = null)
    {
        var collection = ForgeMatching.CollectMembers(type, includeFields, isSourceSide, forgeAssembly);

        foreach (var skip in collection.Skipped)
        {
            switch (skip.Reason)
            {
                case MemberSkipReason.Inaccessible:
                    inaccessible?.Add(new InaccessibleMember(skip.Key, skip.Name, DescribeAccessibility(skip.Symbol, forgeAssembly)));
                    break;
                case MemberSkipReason.DuplicateKey when skip.IsDeclaredOnType && forgeMethod != null && diagnostics != null:
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.DuplicateForgeMapTarget,
                        GetSafeLocation(forgeMethod),
                        skip.Key, skip.Name, type.Name));
                    break;
                case MemberSkipReason.FieldsExcluded when skip.IsDeclaredOnType && forgeMethod != null && diagnostics != null:
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.FieldIgnored,
                        GetSafeLocation(forgeMethod),
                        skip.Name,
                        type.Name));
                    break;
            }
        }

        return collection.Members;
    }

    /// <summary>
    /// Flattening resolution. The algorithm lives in <see cref="ForgeMatching.ResolveFlattening"/>, shared
    /// with the analyzer so its FKF100/FKF043/FKF110 decisions match what is generated.
    /// </summary>
    private static bool TryResolveFlattenedMapping(
        INamedTypeSymbol sourceType,
        string destKeyLower,
        ITypeSymbol destMemberType,
        string sourceParamName,
        IAssemblySymbol? forgeAssembly,
        out string flattenExpression,
        out int flatteningDepth,
        out string? flatteningPath,
        out bool depthLimitExceeded,
        out bool ambiguousFlatteningDetected,
        out string? typeMismatchPath,
        out ITypeSymbol? typeMismatchSourceType)
    {
        var r = ForgeMatching.ResolveFlattening(sourceType, destKeyLower, destMemberType, sourceParamName, forgeAssembly);
        flattenExpression = r.Expression;
        flatteningDepth = r.Depth;
        flatteningPath = r.Path;
        depthLimitExceeded = r.DepthExceeded;
        ambiguousFlatteningDetected = r.Ambiguous;
        typeMismatchPath = r.TypeMismatchPath;
        typeMismatchSourceType = r.TypeMismatchType;
        return r.Resolved;
    }

    /// <summary>See <see cref="ForgeMatching.IsReadOnlyMember"/> (walks base types; most-derived declaration wins).</summary>
    private static bool IsReadOnlyMember(INamedTypeSymbol type, string keyLower, IAssemblySymbol? forgeAssembly = null)
        => ForgeMatching.IsReadOnlyMember(type, keyLower, forgeAssembly);

    /// <summary>See <see cref="ForgeMatching.IsInitOnlyMember"/>.</summary>
    private static bool IsInitOnlyMember(INamedTypeSymbol type, string keyLower, IAssemblySymbol? forgeAssembly = null)
        => ForgeMatching.IsInitOnlyMember(type, keyLower, forgeAssembly);

    /// <summary>
    /// Nested forge lookup — the shared <see cref="ForgeMatching.FindNestedForge"/>, which the analyzer also
    /// uses (FKF300). <paramref name="methodName"/> is how generated code calls it (qualified for a
    /// [ForgeUses] class). With <paramref name="diagnostics"/> and <paramref name="memberName"/>, reports
    /// FKF523 for each [ForgeUses] match that lost to the first one.
    /// </summary>
    private static bool FindNestedForgeMethod(
        INamedTypeSymbol forgeClass,
        ITypeSymbol sourceType,
        ITypeSymbol destType,
        out string? methodName,
        Microsoft.CodeAnalysis.Compilation? compilation = null,
        IReadOnlyList<string>? includedForgeClasses = null,
        List<DiagnosticInfo>? diagnostics = null,
        string? memberName = null)
    {
        var match = ForgeMatching.FindNestedForge(forgeClass, sourceType, destType, ResolveForgeClassesByName(compilation, includedForgeClasses));
        methodName = match?.CallName;
        if (match == null)
            return false;

        if (diagnostics != null && memberName != null)
            ReportShadowedNestedForge(match, forgeClass, sourceType, destType, memberName, diagnostics);
        return true;
    }

    /// <summary>FKF523 for each [ForgeUses] nested forge method that lost to <paramref name="match"/>.</summary>
    private static void ReportShadowedNestedForge(
        ForgeMethodMatch match,
        INamedTypeSymbol forgeClass,
        ITypeSymbol sourceType,
        ITypeSymbol destType,
        string memberName,
        List<DiagnosticInfo> diagnostics)
    {
        if (match.UsedClass == null) return;
        foreach (var (shadowedClass, shadowedMethod) in match.Shadowed)
        {
            diagnostics.Add(DiagnosticInfo.Create(
                ForgeDiagnostics.ShadowedNestedForgeMethod,
                forgeClass.Locations[0],
                memberName,
                $"{TypeIdentity(sourceType)} → {TypeIdentity(destType)}",
                $"{match.UsedClass.ToDisplayString()}.{match.Method.Name}",
                $"{shadowedClass.ToDisplayString()}.{shadowedMethod.Name}"));
        }
    }

    /// <summary>
    /// Resolves a [ForgeMap] Condition method by name: searches the current forge class first,
    /// then falls back to [ForgeUses]-included classes in declaration order. If the name matches
    /// methods in more than one included class, the first is used and <paramref name="shadowedBy"/>
    /// is populated so the caller can emit a diagnostic — resolution is never silent.
    /// </summary>
    private static bool IsValidConditionMethodSignature(IMethodSymbol m, ITypeSymbol sourceType, Microsoft.CodeAnalysis.Compilation compilation)
    {
        return m.IsStatic
            && m.Parameters.Length == 1
            && ConditionParameterAcceptsSource(m.Parameters[0].Type, sourceType, compilation)
            && m.ReturnType.ToDisplayString() == "bool"
            && (m.DeclaredAccessibility == Accessibility.Public || m.DeclaredAccessibility == Accessibility.Internal);
    }

    /// <summary>
    /// A condition method's parameter takes the source type itself, or a type the source converts to by an
    /// implicit reference conversion (a base class or interface). That lets a condition written for a base
    /// type — e.g. on a <c>[ForgeMap]</c> member inherited by the destination — serve derived sources.
    /// </summary>
    private static bool ConditionParameterAcceptsSource(ITypeSymbol parameterType, ITypeSymbol sourceType, Microsoft.CodeAnalysis.Compilation compilation)
    {
        if (TypeIdentity(parameterType) == TypeIdentity(sourceType))
            return true;
        var conversion = compilation.ClassifyCommonConversion(sourceType, parameterType);
        return conversion.Exists && conversion.IsImplicit && conversion.IsReference;
    }

    /// <summary>
    /// Classes searched for condition methods after the forge class itself: <c>[ForgeUses]</c> classes, then
    /// <c>[ForgeIncludes]</c> profile classes (a profile's DTO conditions keep working for derived forges).
    /// </summary>
    private static IReadOnlyList<string>? ConditionLookupClasses(
        IReadOnlyList<string>? includedForgeClasses,
        IReadOnlyList<string>? includedProfileClasses)
    {
        if (includedProfileClasses == null || includedProfileClasses.Count == 0) return includedForgeClasses;
        if (includedForgeClasses == null || includedForgeClasses.Count == 0) return includedProfileClasses;
        return includedForgeClasses.Concat(includedProfileClasses).Distinct().ToList();
    }

    /// <summary>The argument of a condition call: the source, cast to the condition's parameter type when that differs.</summary>
    private static string ConditionArgument(MemberAssignmentModel assignment, ForgeMethodModel method)
        => assignment.ConditionArgumentType != null
            ? $"({assignment.ConditionArgumentType}){method.SourceParameterName}"
            : method.SourceParameterName;

    private static IMethodSymbol? ResolveConditionMethod(
        INamedTypeSymbol forgeClass,
        string conditionMethodName,
        Microsoft.CodeAnalysis.Compilation compilation,
        IReadOnlyList<string>? includedForgeClasses,
        ITypeSymbol sourceType,
        out string? qualifiedMethodName,
        out string? shadowedBy)
    {
        qualifiedMethodName = null;
        shadowedBy = null;

        var localMatch = forgeClass.GetMembers()
            .OfType<IMethodSymbol>()
            .FirstOrDefault(m => m.Name == conditionMethodName && IsValidConditionMethodSignature(m, sourceType, compilation));
        if (localMatch != null)
        {
            qualifiedMethodName = conditionMethodName;
            return localMatch;
        }

        // If there's a name match locally but it didn't pass the signature filter, fall through
        // to included classes — a valid method there should still be found.

        if (includedForgeClasses == null || includedForgeClasses.Count == 0)
        {
            // Check if there's a name match with invalid signature to give a better diagnostic
            var invalidLocal = forgeClass.GetMembers()
                .OfType<IMethodSymbol>()
                .FirstOrDefault(m => m.Name == conditionMethodName);
            return invalidLocal;
        }

        IMethodSymbol? firstMatch = null;

        foreach (var includedFqn in includedForgeClasses)
        {
            var includedClass = ResolveTypeByDisplayName(compilation, includedFqn);
            if (includedClass == null) continue;

            var candidate = includedClass.GetMembers()
                .OfType<IMethodSymbol>()
                .FirstOrDefault(m => m.Name == conditionMethodName && IsValidConditionMethodSignature(m, sourceType, compilation));
            if (candidate == null) continue;

            if (firstMatch == null)
            {
                firstMatch = candidate;
                qualifiedMethodName = $"{includedClass.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}.{conditionMethodName}";
            }
            else
            {
                shadowedBy = $"{includedClass.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}.{conditionMethodName}";
            }
        }

        if (firstMatch != null)
            return firstMatch;

        // No valid match anywhere — return first name match (from local or included) for diagnostics
        var fallbackLocal = forgeClass.GetMembers()
            .OfType<IMethodSymbol>()
            .FirstOrDefault(m => m.Name == conditionMethodName);
        if (fallbackLocal != null)
            return fallbackLocal;

        foreach (var includedFqn in includedForgeClasses)
        {
            var includedClass = ResolveTypeByDisplayName(compilation, includedFqn);
            if (includedClass == null) continue;

            var fallback = includedClass.GetMembers()
                .OfType<IMethodSymbol>()
                .FirstOrDefault(m => m.Name == conditionMethodName);
            if (fallback != null)
                return fallback;
        }

        return null;
    }

    /// <summary>
    /// Checks if a method has the required shape for a forge mapping method.
    /// Valid shapes (see <see cref="ForgeMatching.GetSignatureShapeViolation"/>): create (non-void, one parameter),
    /// update (void, two parameters), and generic create (type parameters, the source plus Func mappers).
    /// </summary>
    private static bool IsForgeMethodShape(IMethodSymbol method) => ForgeMatching.IsForgeMethodShape(method);

    /// <summary>
    /// Describes why a method does not have a valid forge method shape, phrased to complete
    /// "Method 'X' has [ForgeMethod] but ...". Returns null when the shape is valid.
    /// Must stay in sync with <see cref="IsForgeMethodShape"/>.
    /// </summary>
    private static string? GetForgeMethodShapeViolation(IMethodSymbol method)
    {
        if (!method.IsStatic)
            return "is not static";
        if (!method.IsPartialDefinition)
            return "is not declared partial";
        return ForgeMatching.GetSignatureShapeViolation(method);
    }

    /// <summary>
    /// True when a method is declared with the <c>partial</c> modifier and has a body
    /// (a user-written implementation part). These are reported as FKF020, not FKF021.
    /// </summary>
    private static bool IsPartialWithBody(IMethodSymbol method, System.Threading.CancellationToken ct)
    {
        foreach (var syntaxRef in method.DeclaringSyntaxReferences)
        {
            if (syntaxRef.GetSyntax(ct) is MethodDeclarationSyntax mds &&
                mds.Modifiers.Any(SyntaxKind.PartialKeyword) &&
                (mds.Body != null || mds.ExpressionBody != null))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Checks if a method is an update (in-place modification) method.
    /// Update methods must be static partial, return void, accept two parameters (source and destination),
    /// and not be generic.
    /// </summary>
    private static bool IsUpdateMethodShape(IMethodSymbol method)
    {
        // OriginalDefinition: a generic [ForgeIncludes] profile method is extracted constructed for its consumer
        return method.IsStatic &&
               method.OriginalDefinition.IsPartialDefinition &&
               ForgeMatching.IsUpdateShape(method);
    }

    // ─── Converter Helpers ──────────────────────────────────────────────────

    /// <summary>
    /// Converter lookup — the shared <see cref="ForgeMatching.FindConverter"/>, which the analyzer also uses.
    /// <paramref name="converterName"/> is how generated code calls it (qualified for a [ForgeUses] class).
    /// </summary>
    private static bool FindConverterMethod(
        INamedTypeSymbol forgeClass,
        ITypeSymbol sourceType,
        ITypeSymbol destType,
        out string? converterName,
        Microsoft.CodeAnalysis.Compilation? compilation = null,
        IReadOnlyList<string>? includedForgeClasses = null)
    {
        var match = ForgeMatching.FindConverter(forgeClass, sourceType, destType, ResolveForgeClassesByName(compilation, includedForgeClasses));
        converterName = match?.CallName;
        return match != null;
    }

    /// <summary>
    /// Validated [ForgeUses] or [ForgeIncludes] class names (see <see cref="ExtractAndValidateForgeUses"/>) as symbols, in order.
    /// </summary>
    private static IReadOnlyList<INamedTypeSymbol> ResolveForgeClassesByName(
        Microsoft.CodeAnalysis.Compilation? compilation,
        IReadOnlyList<string>? includedForgeClasses)
    {
        if (compilation == null || includedForgeClasses == null || includedForgeClasses.Count == 0)
            return Array.Empty<INamedTypeSymbol>();
        var result = new List<INamedTypeSymbol>(includedForgeClasses.Count);
        foreach (var fqn in includedForgeClasses)
        {
            if (ResolveTypeByDisplayName(compilation, fqn) is INamedTypeSymbol used)
                result.Add(used);
        }
        return result;
    }

    /// <summary>
    /// A doc-comment reference to a type. A plain name is <c>&lt;see cref="Name"/&gt;</c>. A cref can only name a
    /// generic definition (braces declare type parameters, not arguments), so a constructed generic type links to its
    /// definition with the actual type as the text: <c>&lt;see cref="Dictionary{T1, T2}"&gt;Dictionary&amp;lt;string,
    /// PersonDto&amp;gt;&lt;/see&gt;</c>. Names that can't be crefs (arrays, nullable value types, tuples, types nested
    /// in generic types) become <c>&lt;c&gt;...&lt;/c&gt;</c>. A raw <c>&lt;</c> in a doc comment is malformed XML.
    /// </summary>
    private static string DocTypeReference(string typeName)
    {
        static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        if (typeName.IndexOfAny(new[] { '[', '?', '(', '*' }) >= 0)
            return $"<c>{Escape(typeName)}</c>";

        int open = typeName.IndexOf('<');
        if (open < 0)
            return $"<see cref=\"{typeName}\"/>";

        // Arity from the top-level commas; only when the argument list closes the name (not Outer<T>.Inner)
        int depth = 0, arity = 1, close = -1;
        for (int i = open; i < typeName.Length; i++)
        {
            char c = typeName[i];
            if (c == '<') depth++;
            else if (c == '>' && --depth == 0) { close = i; break; }
            else if (c == ',' && depth == 1) arity++;
        }
        if (close != typeName.Length - 1)
            return $"<c>{Escape(typeName)}</c>";

        var placeholders = string.Join(", ", Enumerable.Range(1, arity).Select(i => "T" + i));
        return $"<see cref=\"{typeName.Substring(0, open)}{{{placeholders}}}\">{Escape(typeName)}</see>";
    }

    /// <summary>The partial implementation's signature for a non-update method (generic parts included).</summary>
    private static string CreateSignature(ForgeMethodModel method) =>
        $"{method.Accessibility} static partial {method.DestTypeShortName} {method.MethodName}{method.TypeParameterList}" +
        $"({method.SourceTypeShortName} {method.SourceParameterName}{method.ExtraParameters}){method.ConstraintClauses}";

    private static readonly SymbolDisplayFormat SignatureTypeFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    /// <summary>
    /// The generic parts of a generic forge method's implementation signature: type parameter list, the parameters
    /// after the source (and their names, for the extension forwarder), and the constraint clauses, which a partial
    /// method's implementation must repeat.
    /// </summary>
    private static (string TypeParameters, string ExtraParameters, string ExtraArguments, string Constraints) BuildGenericSignature(IMethodSymbol method)
    {
        var typeParameters = "<" + string.Join(", ", method.TypeParameters.Select(t => ForgeMatching.EscapeIdentifier(t.Name))) + ">";
        var mapperParameters = method.Parameters.Skip(ForgeMatching.FirstMapperIndex(method)).ToList();
        var extraParameters = string.Concat(mapperParameters.Select(p => $", {p.Type.ToDisplayString(SignatureTypeFormat)} {ForgeMatching.EscapeIdentifier(p.Name)}"));
        var extraArguments = string.Concat(mapperParameters.Select(p => $", {ForgeMatching.EscapeIdentifier(p.Name)}"));

        var constraints = new StringBuilder();
        foreach (var tp in method.TypeParameters)
        {
            var parts = new List<string>();
            if (tp.HasReferenceTypeConstraint)
                parts.Add(tp.ReferenceTypeConstraintNullableAnnotation == NullableAnnotation.Annotated ? "class?" : "class");
            else if (tp.HasUnmanagedTypeConstraint)
                parts.Add("unmanaged");
            else if (tp.HasValueTypeConstraint)
                parts.Add("struct");
            else if (tp.HasNotNullConstraint)
                parts.Add("notnull");
            foreach (var constraintType in tp.ConstraintTypes)
                parts.Add(constraintType.ToDisplayString(SignatureTypeFormat));
            if (tp.HasConstructorConstraint)
                parts.Add("new()");
            if (parts.Count > 0)
                constraints.Append($" where {ForgeMatching.EscapeIdentifier(tp.Name)} : {string.Join(", ", parts)}");
        }
        return (typeParameters, extraParameters, extraArguments, constraints.ToString());
    }

    /// <summary>
    /// A call of a generic forge method's mapper parameter on <paramref name="accessor"/>. A value that can be null
    /// isn't passed to the mapper; the expression is <paramref name="nullFallback"/> instead (as for nested forge methods).
    /// </summary>
    private static string BuildMapperCall(string mapperName, string accessor, ITypeSymbol sourceType, string nullFallback)
        => sourceType.IsValueType && sourceType.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T
            ? $"{mapperName}({accessor})"
            : $"{accessor} != null ? {mapperName}({accessor}) : {nullFallback}";

    private static void GenerateExtensionMethod(StringBuilder sb, ForgeMethodModel method, string forgeClassName, string indent)
    {
        if (method.MethodKind == ForgeMethodKind.CollectionProject || method.MethodKind == ForgeMethodKind.DictionaryProject)
            return;

        sb.AppendLine();
        // A cref names a generic method with placeholder type parameters (T1, T2, ...), as DocTypeReference does for types
        var crefTypeParameters = method.TypeParameterList.Length == 0
            ? ""
            : "{" + string.Join(", ", Enumerable.Range(1, method.TypeParameterList.Count(c => c == ',') + 1).Select(i => $"T{i}")) + "}";
        sb.AppendLine($"{indent}/// <summary>Extension method forwarder to <see cref=\"{forgeClassName}.{method.MethodName}{crefTypeParameters}\"/>. Auto-generated by FreakyKit.Forge.</summary>");
        sb.AppendLine($"{indent}[GeneratedCode(\"FreakyKit.Forge.Generator\", \"1.0.0\")]");
        sb.AppendLine($"{indent}[DebuggerStepThrough]");

        if (method.MethodKind == ForgeMethodKind.Update)
        {
            sb.AppendLine($"{indent}public static void {method.MethodName}{method.TypeParameterList}(this {method.SourceTypeShortName} {method.SourceParameterName}, {method.DestTypeShortName} {method.DestParameterName}{method.ExtraParameters}){method.ConstraintClauses}");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}    {forgeClassName}.{method.MethodName}{method.TypeParameterList}({method.SourceParameterName}, {method.DestParameterName}{method.ExtraArguments});");
            sb.AppendLine($"{indent}}}");
        }
        else
        {
            sb.AppendLine($"{indent}public static {method.DestTypeShortName} {method.MethodName}{method.TypeParameterList}(this {method.SourceTypeShortName} {method.SourceParameterName}{method.ExtraParameters}){method.ConstraintClauses}");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}    return {forgeClassName}.{method.MethodName}{method.TypeParameterList}({method.SourceParameterName}{method.ExtraArguments});");
            sb.AppendLine($"{indent}}}");
        }
    }

    // ─── Collection Helpers ─────────────────────────────────────────────────

    /// <summary>
    /// Builds a collection → collection mapping whose element mapping was decided by the shared
    /// <see cref="ForgeMatching.ClassifyPair"/>. Reports FKF523 for shadowed nested element methods.
    /// </summary>
    private static bool TryResolveCollectionMapping(
        ITypeSymbol srcType, ITypeSymbol destType,
        ElementMapping element,
        INamedTypeSymbol forgeClass,
        string sourceParamName, string srcMemberName,
        out string expression,
        out CollectionMappingInfo? info,
        List<DiagnosticInfo>? diagnostics = null)
    {
        expression = "";
        info = null;
        var paramName = sourceParamName;

        var srcElem = GetCollectionElementType(srcType);
        var destElem = GetCollectionElementType(destType);
        if (srcElem == null || destElem == null) return false;

        var srcAccessor = $"{paramName}.{srcMemberName}";

        // Determine the LINQ materialization suffix
        string suffix;
        if (destType is IArrayTypeSymbol)
            suffix = ".ToArray()";
        else if (IsHashSetType(destType))
            suffix = ".ToHashSet()";
        else if (IsImmutableArrayType(destType))
            suffix = ".ToImmutableArray()";
        else if (IsImmutableListType(destType))
            suffix = ".ToImmutableList()";
        else if (IsImmutableHashSetType(destType))
            suffix = ".ToImmutableHashSet()";
        else if (IsReadOnlyCollectionType(destType))
            suffix = ".ToList().AsReadOnly()";
        else
            suffix = ".ToList()";

        // Null-safe collection mapping: if source collection is a reference type, guard against null
        bool srcIsRefType = srcType.IsReferenceType;
        var nullFallback = destType.IsValueType ? "default" : "null";

        // EF Core translates .ToList() and .ToArray() reliably. Other materializers don't translate;
        // they exclude from the expression property with FKF506 at the caller.
        bool materializerTranslatable = suffix == ".ToList()" || suffix == ".ToArray()";
        var expressionMaterializer = materializerTranslatable ? suffix : null;

        if (element.Strategy == ElementStrategy.Same)
        {
            // Same element type: just materialize. Same C# expression works in both paths.
            if (srcIsRefType)
                expression = $"{srcAccessor} != null ? {srcAccessor}{suffix} : {nullFallback}";
            else
                expression = $"{srcAccessor}{suffix}";

            info = new CollectionMappingInfo(
                elementForgeMethod: null,
                sourceAccessor: srcAccessor,
                expressionMaterializer: expressionMaterializer,
                destinationSuffix: suffix,
                sourceIsRefType: srcIsRefType,
                sameElementType: true);
            return true;
        }

        // Different element types: nested forge method, converter or (generic forge method) mapper per element
        var elementMethodName = element.CallName!;
        if (element.Strategy == ElementStrategy.Nested)
        {
            if (diagnostics != null)
                ReportShadowedNestedForge(element.Method, forgeClass, srcElem, destElem, srcMemberName, diagnostics);
            var nestedName = elementMethodName;
            if (srcIsRefType)
                expression = $"{srcAccessor} != null ? {srcAccessor}.Select({ElementVariable} => {nestedName}({ElementVariable})){suffix} : {nullFallback}";
            else
                expression = $"{srcAccessor}.Select({ElementVariable} => {nestedName}({ElementVariable})){suffix}";

            info = new CollectionMappingInfo(
                elementForgeMethod: nestedName,
                sourceAccessor: srcAccessor,
                expressionMaterializer: expressionMaterializer,
                destinationSuffix: suffix,
                sourceIsRefType: srcIsRefType,
                sameElementType: false);
            return true;
        }

        // [ForgeConverter] per element
        {
            var converterName = elementMethodName;
            if (srcIsRefType)
                expression = $"{srcAccessor} != null ? {srcAccessor}.Select({ElementVariable} => {converterName}({ElementVariable})){suffix} : {nullFallback}";
            else
                expression = $"{srcAccessor}.Select({ElementVariable} => {converterName}({ElementVariable})){suffix}";

            info = new CollectionMappingInfo(
                elementForgeMethod: converterName,
                sourceAccessor: srcAccessor,
                expressionMaterializer: expressionMaterializer,
                destinationSuffix: suffix,
                sourceIsRefType: srcIsRefType,
                sameElementType: false);
            return true;
        }
    }

    /// <summary>Metadata about a resolved collection mapping; used by the expression-mode post-pass.</summary>
    private sealed class CollectionMappingInfo
    {
        public string? ElementForgeMethod { get; }
        public string? SourceAccessor { get; }
        public string? ExpressionMaterializer { get; }
        public string DestinationSuffix { get; }
        public bool SourceIsRefType { get; }
        public bool SameElementType { get; }
        public CollectionMappingInfo(string? elementForgeMethod, string? sourceAccessor, string? expressionMaterializer, string destinationSuffix, bool sourceIsRefType, bool sameElementType)
        {
            ElementForgeMethod = elementForgeMethod;
            SourceAccessor = sourceAccessor;
            ExpressionMaterializer = expressionMaterializer;
            DestinationSuffix = destinationSuffix;
            SourceIsRefType = sourceIsRefType;
            SameElementType = sameElementType;
        }
    }

    /// <summary>See <see cref="ForgeMatching.GetDictionaryKeyValueTypes"/>.</summary>
    private static bool GetDictionaryKeyValueTypes(ITypeSymbol type, out ITypeSymbol? keyType, out ITypeSymbol? valueType)
        => ForgeMatching.GetDictionaryKeyValueTypes(type, out keyType, out valueType);

    /// <summary>
    /// Builds a dictionary → dictionary mapping whose value mapping was decided by the shared
    /// <see cref="ForgeMatching.ClassifyPair"/>. Reports FKF523 for shadowed nested value methods.
    /// </summary>
    private static bool TryResolveDictionaryMapping(
        ITypeSymbol srcType, ITypeSymbol destType,
        ElementMapping value,
        INamedTypeSymbol forgeClass,
        string sourceParamName, string srcMemberName,
        out string expression,
        List<DiagnosticInfo>? diagnostics = null)
    {
        expression = "";
        if (!GetDictionaryKeyValueTypes(srcType, out _, out var srcVal)) return false;
        if (!GetDictionaryKeyValueTypes(destType, out var destKey, out var destVal)) return false;

        var srcAccessor = $"{sourceParamName}.{srcMemberName}";
        var srcIsRefType = srcType.IsReferenceType;

        string expr;
        if (value.Strategy == ElementStrategy.Same)
        {
            expr = $"new {GetConcreteDictShortName(destType, destKey!, destVal!)}({srcAccessor})";
        }
        else
        {
            if (value.Strategy == ElementStrategy.Nested && diagnostics != null)
                ReportShadowedNestedForge(value.Method!, forgeClass, srcVal!, destVal!, srcMemberName, diagnostics);
            var entry = EntryVariable;
            expr = $"{srcAccessor}.ToDictionary({entry} => {entry}.Key, {entry} => {value.CallName}({entry}.Value))";
        }
        expression = srcIsRefType ? $"{srcAccessor} != null ? {expr} : null" : expr;
        return true;
    }

    /// <summary>See <see cref="ForgeMatching.GetCollectionElementType"/>.</summary>
    private static ITypeSymbol? GetCollectionElementType(ITypeSymbol type) => ForgeMatching.GetCollectionElementType(type);

    private static bool IsHashSetType(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol named && named.IsGenericType)
        {
            var def = named.OriginalDefinition.ToDisplayString();
            if (def == "System.Collections.Generic.HashSet<T>" ||
                def == "System.Collections.Generic.ISet<T>")
                return true;
        }
        return false;
    }

    private static bool IsImmutableArrayType(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol named && named.IsGenericType)
        {
            var def = named.OriginalDefinition.ToDisplayString();
            return def == "System.Collections.Immutable.ImmutableArray<T>";
        }
        return false;
    }

    private static bool IsImmutableListType(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol named && named.IsGenericType)
        {
            var def = named.OriginalDefinition.ToDisplayString();
            return def == "System.Collections.Immutable.ImmutableList<T>" ||
                   def == "System.Collections.Immutable.IImmutableList<T>";
        }
        return false;
    }

    private static bool IsImmutableHashSetType(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol named && named.IsGenericType)
        {
            var def = named.OriginalDefinition.ToDisplayString();
            return def == "System.Collections.Immutable.ImmutableHashSet<T>" ||
                   def == "System.Collections.Immutable.IImmutableSet<T>";
        }
        return false;
    }

    private static bool IsReadOnlyCollectionType(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol named && named.IsGenericType)
        {
            var def = named.OriginalDefinition.ToDisplayString();
            return def == "System.Collections.ObjectModel.ReadOnlyCollection<T>";
        }
        return false;
    }

    /// <summary>
    /// True if the type is a mutable collection (or interface signalling a mutable collection)
    /// such that same-type member assignment should produce a copy-constructor expression by
    /// default rather than direct reference assignment.
    ///
    /// Immutable types (ImmutableArray, ImmutableList, ImmutableHashSet, IImmutableList, IImmutableSet)
    /// return false — sharing references is safe for them.
    /// </summary>
    private static bool IsMutableSameTypeCollection(ITypeSymbol type)
    {
        // Arrays are mutable (elements can be reassigned)
        if (type is IArrayTypeSymbol) return true;

        if (type is INamedTypeSymbol named && named.IsGenericType)
        {
            var def = named.OriginalDefinition.ToDisplayString();
            return def switch
            {
                "System.Collections.Generic.List<T>" => true,
                "System.Collections.Generic.IList<T>" => true,
                "System.Collections.Generic.ICollection<T>" => true,
                "System.Collections.Generic.IEnumerable<T>" => true,
                "System.Collections.Generic.IReadOnlyList<T>" => true,
                "System.Collections.Generic.IReadOnlyCollection<T>" => true,
                "System.Collections.Generic.HashSet<T>" => true,
                "System.Collections.Generic.ISet<T>" => true,
                "System.Collections.Generic.Dictionary<TKey, TValue>" => true,
                "System.Collections.Generic.IDictionary<TKey, TValue>" => true,
                "System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>" => true,
                "System.Collections.ObjectModel.Collection<T>" => true,
                "System.Collections.ObjectModel.ReadOnlyCollection<T>" => true,
                _ => false,
            };
        }

        return false;
    }

    /// <summary>
    /// Returns the C# expression that copies the value of <paramref name="srcAccessor"/> into a
    /// new instance of the same collection type. Picks the right materializer per type. The
    /// resulting expression assumes the source is non-null; callers are responsible for adding
    /// a null-guard ternary when the source type is a reference type.
    /// </summary>
    private static string BuildSameTypeCollectionCopyExpression(ITypeSymbol type, string srcAccessor)
    {
        // Array: .ToArray() — works for both T[] and any IEnumerable<T> source
        if (type is IArrayTypeSymbol arrayType)
            return $"{srcAccessor}.ToArray()";

        if (type is INamedTypeSymbol named && named.IsGenericType)
        {
            var def = named.OriginalDefinition.ToDisplayString();
            var shortName = BuildShortTypeName(type);

            return def switch
            {
                "System.Collections.Generic.List<T>" => $"new {shortName}({srcAccessor})",
                "System.Collections.Generic.IList<T>" => $"new List<{GetCSharpKeyword(named.TypeArguments[0])}>({srcAccessor})",
                "System.Collections.Generic.ICollection<T>" => $"new List<{GetCSharpKeyword(named.TypeArguments[0])}>({srcAccessor})",
                "System.Collections.Generic.IEnumerable<T>" => $"new List<{GetCSharpKeyword(named.TypeArguments[0])}>({srcAccessor})",
                "System.Collections.Generic.IReadOnlyList<T>" => $"new List<{GetCSharpKeyword(named.TypeArguments[0])}>({srcAccessor})",
                "System.Collections.Generic.IReadOnlyCollection<T>" => $"new List<{GetCSharpKeyword(named.TypeArguments[0])}>({srcAccessor})",
                "System.Collections.Generic.HashSet<T>" => $"new {shortName}({srcAccessor})",
                "System.Collections.Generic.ISet<T>" => $"new HashSet<{GetCSharpKeyword(named.TypeArguments[0])}>({srcAccessor})",
                "System.Collections.Generic.Dictionary<TKey, TValue>" => $"new {shortName}({srcAccessor})",
                "System.Collections.Generic.IDictionary<TKey, TValue>" => $"new Dictionary<{GetCSharpKeyword(named.TypeArguments[0])}, {GetCSharpKeyword(named.TypeArguments[1])}>({srcAccessor})",
                "System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>" => $"new Dictionary<{GetCSharpKeyword(named.TypeArguments[0])}, {GetCSharpKeyword(named.TypeArguments[1])}>({srcAccessor})",
                "System.Collections.ObjectModel.Collection<T>" => $"new {shortName}(new List<{GetCSharpKeyword(named.TypeArguments[0])}>({srcAccessor}))",
                "System.Collections.ObjectModel.ReadOnlyCollection<T>" => $"new {shortName}(new List<{GetCSharpKeyword(named.TypeArguments[0])}>({srcAccessor}))",
                _ => srcAccessor, // Fallback: should not happen if caller checks IsMutableSameTypeCollection first
            };
        }

        // Fallback: direct assignment (e.g. unknown types)
        return srcAccessor;
    }

    private static bool HasForgeIgnoreAttribute(ISymbol member)
        => ShouldIgnoreMember(member, isSourceSide: true) || ShouldIgnoreMember(member, isSourceSide: false);

    private static bool ShouldIgnoreMember(ISymbol member, bool isSourceSide) => ForgeMatching.IsIgnored(member, isSourceSide);

    private static string? GetForgeMapName(ISymbol member) => ForgeMatching.GetForgeMapName(member);

    /// <summary>
    /// The C# literal for <c>[ForgeMap(DefaultValue = ...)]</c>, or null if not set. Built from the typed
    /// constant so enum members render as a cast to their enum type (the raw value is the underlying
    /// integer, which only converts implicitly when it is 0).
    /// </summary>
    private static string? GetForgeDefaultValue(ISymbol member)
    {
        var attr = member.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeMapAttribute");
        if (attr == null) return null;
        foreach (var namedArg in attr.NamedArguments)
        {
            if (namedArg.Key != "DefaultValue" || namedArg.Value.IsNull || namedArg.Value.Value is null)
                continue;
            var constant = namedArg.Value;
            if (constant.Kind == TypedConstantKind.Enum && constant.Type != null)
                return $"(({BuildShortTypeName(constant.Type)})({FormatLiteral(constant.Value)}))";
            return FormatLiteral(constant.Value);
        }
        return null;
    }

    /// <summary>
    /// Reads <c>IgnoreIfNull</c> from <c>[ForgeMap]</c> on the given symbol. Returns:
    ///   - <c>true</c> if the attribute is present AND IgnoreIfNull was explicitly set to True
    ///   - <c>false</c> if the attribute is present AND IgnoreIfNull was explicitly set to False
    ///   - <c>null</c> if the attribute is absent OR IgnoreIfNull was set to Inherit
    /// The null case means "no opinion, inherit from method-level setting."
    /// </summary>
    private static bool? GetForgeIgnoreIfNull(ISymbol member)
    {
        var attr = member.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeMapAttribute");
        if (attr == null) return null;
        return GetForgePolicyValue(attr, "IgnoreIfNull");
    }

    /// <summary>
    /// Reads <c>ShareReference</c> from <c>[ForgeMap]</c> on the given symbol. Returns:
    ///   - <c>true</c> if the attribute is present AND ShareReference was explicitly set to True
    ///   - <c>false</c> if the attribute is present AND ShareReference was explicitly set to False
    ///   - <c>null</c> if the attribute is absent OR ShareReference was set to Inherit
    /// The null case means "no opinion, inherit from method/default."
    /// </summary>
    private static bool? GetForgeMapShareReference(ISymbol? member)
    {
        if (member == null) return null;
        var attr = member.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeMapAttribute");
        if (attr == null) return null;
        return GetForgePolicyValue(attr, "ShareReference");
    }

    /// <summary>
    /// Reads a ForgePolicy-typed property from an attribute and returns:
    ///   - true if value is ForgePolicy.True (1)
    ///   - false if value is ForgePolicy.False (2)
    ///   - null if value is ForgePolicy.Inherit (0) or not found
    /// </summary>
    private static bool? GetForgePolicyValue(AttributeData attr, string propertyName)
    {
        foreach (var namedArg in attr.NamedArguments)
        {
            if (namedArg.Key == propertyName && namedArg.Value.Value is int policyValue)
            {
                return policyValue switch
                {
                    0 => null,  // Inherit
                    1 => true,  // True
                    2 => false, // False
                    _ => null
                };
            }
        }
        return null;
    }

    private static int GetForgeMapNullFallback(ISymbol? member)
    {
        if (member == null) return 0; // NullFallback.Null
        var attr = member.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeMapAttribute");
        if (attr == null) return 0;
        foreach (var namedArg in attr.NamedArguments)
        {
            if (namedArg.Key == "NullFallback" && namedArg.Value.Value is int intVal)
                return intVal;
        }
        return 0;
    }

    private static string FormatLiteral(object value)
    {
        return value switch
        {
            string s => $"\"{s.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"",
            bool b => b ? "true" : "false",
            char c => $"'{c}'",
            // Invariant culture: a machine using ',' as decimal separator must not emit `1,5f`
            float f => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "f",
            double d => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "d",
            decimal m => m.ToString(System.Globalization.CultureInfo.InvariantCulture) + "m",
            long l => l.ToString(System.Globalization.CultureInfo.InvariantCulture) + "L",
            ulong ul => ul.ToString(System.Globalization.CultureInfo.InvariantCulture) + "UL",
            uint ui => ui.ToString(System.Globalization.CultureInfo.InvariantCulture) + "U",
            IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            _ => value.ToString()
        };
    }

    private static bool HasForgeAttribute(IMethodSymbol method)
    {
        return method.GetAttributes()
            .Any(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeMethodAttribute");
    }

    private static AttributeData? GetForgeAttribute(IMethodSymbol method)
    {
        return method.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeMethodAttribute");
    }

    private static AttributeData? GetForgeDictionaryAttribute(IMethodSymbol method)
    {
        return method.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeDictionaryAttribute");
    }

    private static (int KeyCasing, int MissingKey, int NullValue) GetDictionaryPolicies(AttributeData? attr)
    {
        int keyCasing = 0; // KeyCasingPolicy.Exact
        int missingKey = 0; // MissingKeyPolicy.Throw
        int nullValue = 0; // NullValuePolicy.Include

        if (attr != null)
        {
            foreach (var namedArg in attr.NamedArguments)
            {
                if (namedArg.Key == "KeyCasing" && namedArg.Value.Value is int kc)
                    keyCasing = kc;
                else if (namedArg.Key == "MissingKey" && namedArg.Value.Value is int mk)
                    missingKey = mk;
                else if (namedArg.Key == "NullValue" && namedArg.Value.Value is int nv)
                    nullValue = nv;
            }
        }

        return (keyCasing, missingKey, nullValue);
    }

    private static GeneratorForgeMode GetForgeMode(AttributeData attr)
    {
        var namedArg = attr.NamedArguments.FirstOrDefault(a => a.Key == "Mode");
        if (namedArg.Value.Value is int val)
            return (GeneratorForgeMode)val;
        return GeneratorForgeMode.Implicit;
    }

    private static bool GetBoolNamedArg(AttributeData attr, string name)
    {
        var namedArg = attr.NamedArguments.FirstOrDefault(a => a.Key == name);
        if (namedArg.Value.Value is bool val)
            return val;
        return false;
    }

    /// <summary>
    /// Reads a ForgePolicy-typed property from an attribute and returns:
    ///   - true if value is ForgePolicy.True (1)
    ///   - false if value is ForgePolicy.False (2) or ForgePolicy.Inherit (0)
    /// Defaults to false if the property is not found or is Inherit.
    /// </summary>
    private static bool GetForgePolicyAsBoolean(AttributeData attr, string propertyName)
    {
        var policy = GetForgePolicyValue(attr, propertyName);
        return policy ?? false;
    }

    private static int GetEnumMappingStrategy(AttributeData? attr)
    {
        if (attr is null) return 0;
        var namedArg = attr.NamedArguments.FirstOrDefault(a => a.Key == "MappingStrategy");
        if (namedArg.Value.Value is int val)
            return val;
        return 0; // Cast
    }

    private static string? GetStringNamedArg(AttributeData attr, string name)
    {
        var namedArg = attr.NamedArguments.FirstOrDefault(a => a.Key == name);
        if (namedArg.Value.Value is string val)
            return val;
        return null;
    }

    private static string AccessibilityToString(Accessibility accessibility) => accessibility switch
    {
        Accessibility.Public => "public",
        Accessibility.Internal => "internal",
        Accessibility.Private => "private",
        Accessibility.Protected => "protected",
        Accessibility.ProtectedOrInternal => "protected internal",
        Accessibility.ProtectedAndInternal => "private protected",
        _ => "public"
    };

    private static List<ContainingTypeInfo> BuildContainingTypeChain(INamedTypeSymbol type)
    {
        var chain = new List<ContainingTypeInfo>();
        var current = type.ContainingType;
        while (current != null)
        {
            var keyword = current.IsRecord
                ? (current.IsValueType ? "record struct" : "record class")
                : (current.IsValueType ? "struct" : "class");
            chain.Add(new ContainingTypeInfo(
                AccessibilityToString(current.DeclaredAccessibility),
                keyword,
                current.Name));
            current = current.ContainingType;
        }
        chain.Reverse(); // outermost first
        return chain;
    }

    // ─── Nullable Helpers ─────────────────────────────────────────────────────

    private enum NullableConversionKind
    {
        /// <summary>Nullable&lt;T&gt; → T: use .Value</summary>
        UnwrapValue,
        /// <summary>T → Nullable&lt;T&gt; or reference-type nullability difference: direct assignment</summary>
        Direct
    }

    private static bool TryResolveEnumStringMapping(
        ITypeSymbol srcType,
        ITypeSymbol destType,
        string srcParamName,
        string srcMemberName,
        ISymbol? srcSymbol,
        ISymbol? destSymbol,
        out string expr)
    {
        expr = "";

        bool srcIsEnum = srcType.TypeKind == TypeKind.Enum;
        bool srcIsString = srcType.SpecialType == SpecialType.System_String;
        bool destIsEnum = destType.TypeKind == TypeKind.Enum;
        bool destIsString = destType.SpecialType == SpecialType.System_String;

        // Case 1: Enum → String
        if (srcIsEnum && destIsString)
        {
            expr = $"{srcParamName}.{srcMemberName}.ToString()";
            return true;
        }

        // Case 2: String → Enum
        if (srcIsString && destIsEnum)
        {
            var destEnumType = (INamedTypeSymbol)destType;
            var destEnumName = BuildShortTypeName(destEnumType);

            // Check for DefaultValue on destSymbol (from [ForgeMap])
            var defaultValue = destSymbol != null ? GetForgeDefaultValue(destSymbol) : null;

            if (defaultValue != null)
            {
                // Use TryParse with fallback: Enum.TryParse<Dest>(..., out var __result) ? __result : fallback
                var literal = defaultValue;
                expr = $"(System.Enum.TryParse<{destEnumName}>({srcParamName}.{srcMemberName}, out var __parsed) ? __parsed : {literal})";
            }
            else
            {
                // Use Parse which throws on invalid
                expr = $"System.Enum.Parse<{destEnumName}>({srcParamName}.{srcMemberName})";
            }
            return true;
        }

        return false;
    }

    // ─── Internal Types ───────────────────────────────────────────────────────

    private enum GeneratorForgeMode { Implicit = 0, Explicit = 1 }

    /// <summary>
    /// Output of the per-class transform. Must have value equality: the incremental driver compares
    /// it with the previous run's value and skips code generation when they are equal.
    /// </summary>
    private sealed class ForgeClassResult : IEquatable<ForgeClassResult>
    {
        public static readonly ForgeClassResult Empty = new(null, System.Array.Empty<DiagnosticInfo>(), hasErrors: false);

        public ForgeClassModel? ClassModel { get; }
        public IReadOnlyList<DiagnosticInfo> Diagnostics { get; }
        public bool HasErrors { get; }

        public ForgeClassResult(ForgeClassModel? classModel, IReadOnlyList<DiagnosticInfo> diagnostics, bool hasErrors)
        {
            ClassModel = classModel;
            Diagnostics = diagnostics;
            HasErrors = hasErrors;
        }

        public bool Equals(ForgeClassResult? other)
        {
            if (other is null) return false;
            if (ReferenceEquals(this, other)) return true;
            return HasErrors == other.HasErrors
                && Equals(ClassModel, other.ClassModel)
                && Diagnostics.SequenceEqual(other.Diagnostics);
        }

        public override bool Equals(object? obj) => Equals(obj as ForgeClassResult);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = HasErrors ? 1 : 0;
                hash = hash * 31 + (ClassModel?.GetHashCode() ?? 0);
                hash = hash * 31 + Diagnostics.Count;
                return hash;
            }
        }
    }

    private static bool GetForgeIgnoreIfDefault(ISymbol? member)
    {
        if (member == null) return false;
        var attr = member.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeMapAttribute");
        if (attr == null) return false;
        foreach (var namedArg in attr.NamedArguments)
        {
            if (namedArg.Key == "IgnoreIfDefault" && namedArg.Value.Value is bool b)
                return b;
        }
        return false;
    }

    private static string? GetForgeConditionMethod(ISymbol? member)
    {
        if (member == null) return null;
        var attr = member.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeMapAttribute");
        if (attr == null) return null;
        foreach (var namedArg in attr.NamedArguments)
        {
            if (namedArg.Key == "Condition" && namedArg.Value.Value is string s)
                return s;
        }
        return null;
    }

    private static (IReadOnlyList<string> IncludedFqns, List<DiagnosticInfo> Diagnostics) ExtractAndValidateForgeUses(
        INamedTypeSymbol forgeClass,
        Microsoft.CodeAnalysis.Compilation compilation,
        List<DiagnosticInfo> parentDiagnostics)
    {
        return ExtractAndValidateForgeClassReferences(
            forgeClass, compilation,
            attributeDisplayName: "FreakyKit.Forge.ForgeUsesAttribute",
            notFoundDiagnostic: ForgeDiagnostics.IncludedForgeClassNotFound,
            notForgeDiagnostic: ForgeDiagnostics.IncludedClassNotForge,
            circularDiagnostic: ForgeDiagnostics.CircularForgeIncludes,
            circularDetector: DetectCircularForgeUses);
    }

    /// <summary>
    /// Detects transitive cycles in ForgeUses relationships.
    /// Returns true if target's ForgeUses includes origin (directly or transitively).
    /// </summary>
    private static bool DetectCircularForgeUses(
        string origin,
        string target,
        Microsoft.CodeAnalysis.Compilation compilation,
        HashSet<string> visited,
        out List<string> cycle)
    {
        cycle = new List<string>();

        if (visited.Contains(target))
            return false;

        visited.Add(target);

        var targetSymbol = ResolveTypeByDisplayName(compilation, target);
        if (targetSymbol == null)
            return false;

        var forgeUsesAttr = targetSymbol.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeUsesAttribute");

        if (forgeUsesAttr == null)
            return false;

        // Check target's ForgeUses for origin
        if (forgeUsesAttr.ConstructorArguments.Length > 0)
        {
            var arg = forgeUsesAttr.ConstructorArguments[0];
            if (arg.Kind == TypedConstantKind.Array)
            {
                foreach (var typeValue in arg.Values)
                {
                    if (typeValue.Value is INamedTypeSymbol includedType)
                    {
                        var includedFqn = includedType.ToDisplayString();

                        // Found direct back-edge to origin
                        if (includedFqn == origin)
                        {
                            cycle.Add(origin);
                            cycle.Add(target);
                            cycle.Add(origin);
                            return true;
                        }

                        // Recurse to check transitive relationships
                        if (DetectCircularForgeUses(origin, includedFqn, compilation, visited, out var innerCycle))
                        {
                            cycle = innerCycle;
                            // Insert current node into the path
                            if (cycle.Count > 0 && cycle[0] == origin)
                                cycle.Insert(1, target);
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Detects classes with [ForgeUses] but missing [Forge] attribute.
    /// Returns a diagnostic if the class has [ForgeUses] but no [Forge], otherwise null.
    /// </summary>
    private static DiagnosticInfo? DetectForgeUsesMissingForge(
        GeneratorAttributeSyntaxContext ctx,
        System.Threading.CancellationToken ct)
    {
        var type = ctx.TargetSymbol as INamedTypeSymbol;
        if (type is null) return null;

        // Check if class has [Forge] attribute
        var hasForgeAttr = type.GetAttributes()
            .Any(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeAttribute");

        // If it already has [Forge], no error
        if (hasForgeAttr) return null;

        // Has [ForgeUses] but no [Forge] — emit FKF524
        return DiagnosticInfo.Create(
            ForgeDiagnostics.ForgeUsesMissingForgeAttribute,
            type.Locations.FirstOrDefault(),
            type.Name);
    }

    /// <summary>
    /// Detects methods with [ForgeMethod] but missing [Forge] on the containing class.
    /// Returns a diagnostic if the method has [ForgeMethod] but its containing class lacks [Forge], otherwise null.
    /// </summary>
    private static DiagnosticInfo? DetectForgeMethodWithoutForge(
        GeneratorAttributeSyntaxContext ctx,
        System.Threading.CancellationToken ct)
    {
        var method = ctx.TargetSymbol as IMethodSymbol;
        if (method is null) return null;

        var containingType = method.ContainingType;
        if (containingType is null) return null;

        // Check if containing class has [Forge] attribute
        var hasForgeAttr = containingType.GetAttributes()
            .Any(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeAttribute");

        // If it already has [Forge], no error
        if (hasForgeAttr) return null;

        // Has [ForgeMethod] but containing class lacks [Forge] — emit FKF525
        return DiagnosticInfo.Create(
            ForgeDiagnostics.ForgeMethodWithoutForgeClass,
            method.Locations.FirstOrDefault(),
            method.Name);
    }

    /// <summary>
    /// Detects methods with [ForgeConverter] but missing [Forge] on the containing class.
    /// Returns a diagnostic if the method has [ForgeConverter] but its containing class lacks [Forge], otherwise null.
    /// </summary>
    private static DiagnosticInfo? DetectForgeConverterWithoutForge(
        GeneratorAttributeSyntaxContext ctx,
        System.Threading.CancellationToken ct)
    {
        var method = ctx.TargetSymbol as IMethodSymbol;
        if (method is null) return null;

        var containingType = method.ContainingType;
        if (containingType is null) return null;

        // Check if containing class has [Forge] attribute
        var hasForgeAttr = containingType.GetAttributes()
            .Any(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeAttribute");

        // If it already has [Forge], no error
        if (hasForgeAttr) return null;

        // Has [ForgeConverter] but containing class lacks [Forge] — emit FKF526
        return DiagnosticInfo.Create(
            ForgeDiagnostics.ForgeConverterWithoutForgeClass,
            method.Locations.FirstOrDefault(),
            method.Name);
    }

    /// <summary>
    /// Detects methods with [ForgePolymorphic] but missing [Forge] on the containing class.
    /// Returns FKF807 if the method has [ForgePolymorphic] but its containing class lacks [Forge], otherwise null.
    /// </summary>
    private static DiagnosticInfo? DetectForgePolymorphicWithoutForge(
        GeneratorAttributeSyntaxContext ctx,
        System.Threading.CancellationToken ct)
    {
        var method = ctx.TargetSymbol as IMethodSymbol;
        if (method is null) return null;

        var containingType = method.ContainingType;
        if (containingType is null) return null;

        var hasForgeAttr = containingType.GetAttributes()
            .Any(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeAttribute");

        if (hasForgeAttr) return null;

        return DiagnosticInfo.Create(
            ForgeDiagnostics.ForgePolymorphicWithoutForgeClass,
            method.Locations.FirstOrDefault(),
            method.Name);
    }

    /// <summary>
    /// The member a <c>[ForgeMap]</c> / <c>[ForgeIgnore]</c> attribute is on, reduced to what FKF527/FKF528 need.
    /// </summary>
    private static AttributeTargetInfo? ExtractAttributeTarget(GeneratorAttributeSyntaxContext ctx, System.Threading.CancellationToken ct)
    {
        var member = ctx.TargetSymbol;
        var containingType = (member as IPropertySymbol)?.ContainingType ?? (member as IFieldSymbol)?.ContainingType;
        if (containingType is null) return null;

        int side = 0;
        var ignoreAttr = member.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeIgnoreAttribute");
        if (ignoreAttr != null)
        {
            var sideArg = ignoreAttr.NamedArguments.FirstOrDefault(a => a.Key == "Side");
            side = sideArg.Key != null && sideArg.Value.Value is int sv ? sv : 0; // 0 Both, 1 Source, 2 Destination
        }

        var location = member.Locations.FirstOrDefault();
        return new AttributeTargetInfo(
            UsageKey(containingType),
            containingType.Name,
            member.Name,
            side,
            location != null && location.IsInSource ? location.SourceTree : null,
            location != null && location.IsInSource ? location.SourceSpan : default);
    }

    /// <summary>
    /// FKF527: [ForgeMap] that cannot take effect. [ForgeMap] works on both sides: on a destination member it picks
    /// the source member; on a source member it renames the lookup key and carries DefaultValue/IgnoreIfNull/
    /// ShareReference/Condition. It only does nothing when no forge method maps from or to the type.
    /// </summary>
    private static DiagnosticInfo? DetectForgeMapWithoutEffect(AttributeTargetInfo target, ForgeTypeUsageIndex usage)
    {
        if (usage.IsSource(target.TypeKey) || usage.IsDestination(target.TypeKey))
            return null;
        return DiagnosticInfo.Create(
            ForgeDiagnostics.ForgeMapOnSourceMember,
            target.Location,
            $"{target.TypeName}.{target.MemberName}",
            $"'{target.TypeName}' is not the source or destination of any forge method");
    }

    /// <summary>
    /// FKF528: [ForgeIgnore] that cannot take effect — the type isn't mapped from or to by any forge
    /// method, or Side names a side the type is never used on.
    /// </summary>
    private static DiagnosticInfo? DetectForgeIgnoreWithoutEffect(AttributeTargetInfo target, ForgeTypeUsageIndex usage)
    {
        bool usedAsSource = usage.IsSource(target.TypeKey);
        bool usedAsDestination = usage.IsDestination(target.TypeKey);

        string? reason = null;
        if (!usedAsSource && !usedAsDestination)
            reason = $"'{target.TypeName}' is not the source or destination of any forge method";
        else if (target.Side == 1 && !usedAsSource)
            reason = $"Side = Source, but '{target.TypeName}' is only used as a destination";
        else if (target.Side == 2 && !usedAsDestination)
            reason = $"Side = Destination, but '{target.TypeName}' is only used as a source";

        if (reason == null) return null;
        return DiagnosticInfo.Create(
            ForgeDiagnostics.ForgeIgnoreOnSourceMember,
            target.Location,
            $"{target.TypeName}.{target.MemberName}",
            reason);
    }

    /// <summary>Type key for FKF527/FKF528: the generic definition's identity, so <c>Wrapper&lt;T&gt;</c> matches <c>Wrapper&lt;Person&gt;</c>.</summary>
    private static string UsageKey(ITypeSymbol type) => TypeIdentity(type.OriginalDefinition);

    /// <summary>
    /// The types one forge class's methods map from and to (create: parameter → return type; update: first
    /// parameter → second parameter; generic create included). Nullable reference annotations are ignored.
    /// <para>
    /// A type reached through a flattening path counts as a source: when a method has
    /// <c>AllowFlattening = true</c>, every type reachable by property navigation from its source type
    /// (up to the flattening depth limit) is read by the generated code, and <c>[ForgeIgnore]</c> on its
    /// members excludes them from flattening.
    /// </para>
    /// </summary>
    private static ForgeTypeUsage? ExtractForgeTypeUsage(GeneratorAttributeSyntaxContext ctx, System.Threading.CancellationToken ct)
    {
        if (ctx.TargetSymbol is not INamedTypeSymbol classSymbol) return null;

        var sources = new SortedSet<string>(StringComparer.Ordinal);
        var destinations = new SortedSet<string>(StringComparer.Ordinal);
        var flatteningRoots = new List<INamedTypeSymbol>();

        foreach (var member in classSymbol.GetMembers())
        {
            ct.ThrowIfCancellationRequested();
            if (member is not IMethodSymbol method || !method.IsStatic || method.MethodKind != MethodKind.Ordinary)
                continue;
            if (ForgeMatching.GetSignatureShapeViolation(method) != null) continue;

            sources.Add(UsageKey(method.Parameters[0].Type));
            destinations.Add(UsageKey(method.ReturnsVoid ? method.Parameters[1].Type : method.ReturnType));

            var forgeMethodAttr = GetForgeAttribute(method);
            if (forgeMethodAttr != null && GetBoolNamedArg(forgeMethodAttr, "AllowFlattening") &&
                method.Parameters[0].Type is INamedTypeSymbol root)
                flatteningRoots.Add(root);
        }

        return new ForgeTypeUsage(sources.ToArray(), destinations.ToArray(), FlatteningReachableKeys(flatteningRoots, ct));
    }

    /// <summary>
    /// Keys of the property types (at any level up to the flattening depth limit) of the roots — the types a
    /// flattening path can pass through.
    /// </summary>
    private static string[] FlatteningReachableKeys(List<INamedTypeSymbol> roots, System.Threading.CancellationToken ct)
    {
        var reachable = new SortedSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var frontier = roots;
        for (int depth = 0; depth <= ForgeMatching.MaxFlatteningDepth && frontier.Count > 0; depth++)
        {
            ct.ThrowIfCancellationRequested();
            var next = new List<INamedTypeSymbol>();
            foreach (var current in frontier)
            {
                if (!visited.Add(TypeIdentity(current))) continue;
                foreach (var member in ForgeMatching.MembersIncludingInherited(current))
                {
                    if (member.IsStatic || member is not IPropertySymbol { IsIndexer: false } prop) continue;
                    if (prop.Type is not INamedTypeSymbol { SpecialType: SpecialType.None } propType) continue;
                    reachable.Add(UsageKey(propType));
                    next.Add(propType);
                }
            }
            frontier = next;
        }
        return reachable.ToArray();
    }

    private static bool IsSupportedDictionaryValueType(ITypeSymbol type)
    {
        var display = type.ToDisplayString();

        // object is always supported (catch-all type)
        if (display == "object") return true;

        // Primitive types
        var primitives = new[]
        {
            "string", "int", "long", "short", "byte", "sbyte", "float", "double", "decimal",
            "bool", "char", "uint", "ulong", "ushort", "System.Guid", "System.DateTime",
            "System.DateTimeOffset", "System.TimeSpan"
        };
        if (primitives.Contains(display)) return true;

        // Nullable primitive types
        if (type is INamedTypeSymbol named && named.IsGenericType && named.Name == "Nullable")
        {
            var underlyingType = named.TypeArguments.FirstOrDefault();
            if (underlyingType != null) return IsSupportedDictionaryValueType(underlyingType);
        }

        // Enum types
        if (type.TypeKind == TypeKind.Enum) return true;

        return false;
    }

    // ─── Shared Forge Class Reference Validation ─────────────────────────────

    /// <summary>
    /// Shared helper for extracting and validating forge class references from an attribute
    /// (ForgeUses or ForgeIncludes). Both attributes have identical structure (params Type[])
    /// and identical validation flow — only the attribute name and diagnostic descriptors differ.
    /// </summary>
    private delegate bool CircularDetector(string origin, string target, Microsoft.CodeAnalysis.Compilation compilation, HashSet<string> visited, out List<string> cycle);

    private static (IReadOnlyList<string> IncludedFqns, List<DiagnosticInfo> Diagnostics) ExtractAndValidateForgeClassReferences(
        INamedTypeSymbol forgeClass,
        Microsoft.CodeAnalysis.Compilation compilation,
        string attributeDisplayName,
        DiagnosticDescriptor notFoundDiagnostic,
        DiagnosticDescriptor notForgeDiagnostic,
        DiagnosticDescriptor circularDiagnostic,
        CircularDetector circularDetector)
    {
        var diagnostics = new List<DiagnosticInfo>();
        var includedFqns = new List<string>();

        var attr = forgeClass.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == attributeDisplayName);

        if (attr == null)
            return (includedFqns, diagnostics);

        if (attr.ConstructorArguments.Length > 0)
        {
            var arg = attr.ConstructorArguments[0];
            if (arg.Kind == TypedConstantKind.Array)
            {
                foreach (var typeValue in arg.Values)
                {
                    if (typeValue.Value is INamedTypeSymbol includedType)
                    {
                        var includedFqn = includedType.ToDisplayString();
                        var forgeClassFqn = forgeClass.ToDisplayString();

                        var includedSymbol = ResolveTypeByDisplayName(compilation, includedFqn);
                        if (includedSymbol == null)
                        {
                            diagnostics.Add(DiagnosticInfo.Create(notFoundDiagnostic, forgeClass.Locations[0], includedFqn));
                            continue;
                        }

                        var hasForgeAttr = includedSymbol.GetAttributes()
                            .Any(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeAttribute");
                        if (!hasForgeAttr)
                        {
                            diagnostics.Add(DiagnosticInfo.Create(notForgeDiagnostic, forgeClass.Locations[0], includedFqn));
                            continue;
                        }

                        if (includedFqn == forgeClassFqn)
                        {
                            diagnostics.Add(DiagnosticInfo.Create(circularDiagnostic, forgeClass.Locations[0],
                                $"{forgeClass.Name} → {forgeClass.Name}"));
                            continue;
                        }

                        if (circularDetector(forgeClassFqn, includedFqn, compilation, new HashSet<string>(), out var cycle))
                        {
                            diagnostics.Add(DiagnosticInfo.Create(circularDiagnostic, forgeClass.Locations[0],
                                string.Join(" → ", cycle)));
                            continue;
                        }

                        includedFqns.Add(includedFqn);
                    }
                }
            }
        }

        return (includedFqns, diagnostics);
    }

    // ─── ForgeIncludes: Extraction & Validation ──────────────────────────────

    /// <summary>
    /// Extracts and validates [ForgeIncludes] attribute on a forge class.
    /// Delegates to shared helper with ForgeIncludes-specific diagnostics (FKF533-538).
    /// </summary>
    private static (IReadOnlyList<string> IncludedFqns, List<DiagnosticInfo> Diagnostics) ExtractAndValidateForgeIncludes(
        INamedTypeSymbol forgeClass,
        Microsoft.CodeAnalysis.Compilation compilation,
        List<DiagnosticInfo> parentDiagnostics)
    {
        return ExtractAndValidateForgeClassReferences(
            forgeClass, compilation,
            attributeDisplayName: "FreakyKit.Forge.ForgeIncludesAttribute",
            notFoundDiagnostic: ForgeDiagnostics.IncludesForgeClassNotFound,
            notForgeDiagnostic: ForgeDiagnostics.IncludesClassNotForge,
            circularDiagnostic: ForgeDiagnostics.CircularForgeIncludesProfile,
            circularDetector: DetectCircularForgeIncludes);
    }

    /// <summary>
    /// Detects transitive cycles in ForgeIncludes relationships.
    /// Returns true if target's ForgeIncludes includes origin (directly or transitively).
    /// </summary>
    private static bool DetectCircularForgeIncludes(
        string origin,
        string target,
        Microsoft.CodeAnalysis.Compilation compilation,
        HashSet<string> visited,
        out List<string> cycle)
    {
        cycle = new List<string>();

        if (visited.Contains(target))
            return false;

        visited.Add(target);

        var targetSymbol = ResolveTypeByDisplayName(compilation, target);
        if (targetSymbol == null)
            return false;

        var forgeIncludesAttr = targetSymbol.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeIncludesAttribute");

        if (forgeIncludesAttr == null)
            return false;

        if (forgeIncludesAttr.ConstructorArguments.Length > 0)
        {
            var arg = forgeIncludesAttr.ConstructorArguments[0];
            if (arg.Kind == TypedConstantKind.Array)
            {
                foreach (var typeValue in arg.Values)
                {
                    if (typeValue.Value is INamedTypeSymbol includedType)
                    {
                        var includedFqn = includedType.ToDisplayString();

                        // Found direct back-edge to origin
                        if (includedFqn == origin)
                        {
                            cycle.Add(origin);
                            cycle.Add(target);
                            cycle.Add(origin);
                            return true;
                        }

                        // Recurse to check transitive relationships
                        if (DetectCircularForgeIncludes(origin, includedFqn, compilation, visited, out var innerCycle))
                        {
                            cycle = innerCycle;
                            if (cycle.Count > 0 && cycle[0] == origin)
                                cycle.Insert(1, target);
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Merges assignments from included profile classes into a consuming method's assignment list.
    /// For each included profile class, finds methods whose source/dest types are base types of
    /// the consuming method's source/dest types, and prepends their assignments (skipping duplicates).
    /// Validates each inherited assignment against the consuming method's destination type:
    /// - Skips assignments whose destination member doesn't exist on the consuming dest type
    /// - Rechecks init-only status against the consuming dest type
    /// - Skips assignments that overlap with the consuming method's constructor parameters
    /// - Returns the set of profile FQNs that had at least one compatible method (for FKF536 aggregation)
    /// A generic profile method arrives constructed for the consuming types; an inherited assignment calling one of
    /// its mappers calls the consuming method's mapper with the same types instead (FKF547 when there is none), and
    /// the names of the consuming mappers called that way are returned so they aren't reported unused (FKF546).
    /// </summary>
    private static (List<MemberAssignmentModel> MergedAssignments, List<DiagnosticInfo> Diagnostics, HashSet<string> CompatibleProfiles, HashSet<string> UsedMappers) MergeIncludedProfileAssignments(
        IMethodSymbol method,
        INamedTypeSymbol forgeClass,
        IReadOnlyList<string> includedProfileFqns,
        List<MemberAssignmentModel> localAssignments,
        Microsoft.CodeAnalysis.Compilation compilation,
        System.Threading.CancellationToken ct,
        ConstructionModel? construction = null,
        Dictionary<string, ForgeMethodModel?>? profileMethodCache = null)
    {
        var diagnostics = new List<DiagnosticInfo>();

        var compatibleProfiles = new HashSet<string>();
        var usedMappers = new HashSet<string>();

        if (includedProfileFqns.Count == 0)
            return (localAssignments, diagnostics, compatibleProfiles, usedMappers);

        var consumingMappers = ForgeMatching.GetMappers(method);

        var srcType = method.Parameters[0].Type;
        var destType = method.ReturnType;
        var srcParamName = ForgeMatching.EscapeIdentifier(method.Parameters[0].Name);
        bool isUpdate = method.ReturnsVoid && method.Parameters.Length >= 2;

        // For update methods, dest type is the second parameter
        if (isUpdate)
            destType = method.Parameters[1].Type;

        // Collect all members on the consuming dest type (walks inheritance chain)
        // Used to validate that inherited assignments reference real members
        var consumingDestMembers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (destType is INamedTypeSymbol destNamedType)
        {
            for (var currentType = destNamedType; currentType != null; currentType = currentType.BaseType)
            {
                foreach (var member in currentType.GetMembers())
                {
                    if (member.IsStatic) continue;
                    if (member is IPropertySymbol prop && !prop.IsIndexer)
                        consumingDestMembers.Add(prop.Name);
                    else if (member is IFieldSymbol field && !field.IsImplicitlyDeclared)
                        consumingDestMembers.Add(field.Name);
                }
            }
        }

        // Build set of constructor-consumed parameter names (case-insensitive)
        var constructorUsedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (construction != null && construction.Kind == ConstructionKind.Parameterized)
        {
            foreach (var arg in construction.ConstructorArgs)
                constructorUsedKeys.Add(arg.ParameterName);
        }

        // Build a set of locally-mapped destination member names for shadowing detection
        var localDestNames = new HashSet<string>(localAssignments.Select(a => a.DestMemberName));

        // Track all destination member names we've already seen (for diamond includes dedup)
        var seenDestNames = new HashSet<string>(localDestNames);

        var inheritedAssignments = new List<MemberAssignmentModel>();

        foreach (var profileFqn in includedProfileFqns)
        {
            // Unreachable in practice: every profile FQN was resolved with this same lookup during
            // [ForgeIncludes] validation, which reports FKF533 and drops it if resolution fails.
            var profileSymbol = ResolveTypeByDisplayName(compilation, profileFqn);
            if (profileSymbol == null) continue;

            // Compatible profile methods: the shared filter the analyzer also uses (forge-shaped, not
            // polymorphic, not collection/dictionary projections, consuming types convert to the profile's)
            foreach (var (_, profileMethod) in ForgeMatching.FindCompatibleProfileMethods(
                         srcType, destType, new[] { profileSymbol }, compilation))
            {
                compatibleProfiles.Add(profileFqn);
                ct.ThrowIfCancellationRequested();

                // Extract profile method (cached across consuming methods). A generic profile method is constructed
                // with the consuming method's types; two consuming methods' type parameters can share a name but not
                // their constraints (which change the code, e.g. null checks), so a constructed one isn't cached.
                var cacheKey = profileMethod.ToDisplayString();
                var cache = profileMethod.IsGenericMethod ? null : profileMethodCache;
                ForgeMethodModel? profileMethodModel;
                if (cache != null && cache.TryGetValue(cacheKey, out var cached))
                {
                    profileMethodModel = cached;
                }
                else
                {
                    var includedForgeClasses = ExtractIncludedForgeClassesForProfile(profileSymbol, compilation);
                    var (extracted, profileDiags) = ExtractForgeMethod(profileMethod, profileSymbol, compilation, ct, includedForgeClasses);
                    profileMethodModel = profileDiags.Any(d => d.Severity == DiagnosticSeverity.Error) ? null : extracted;
                    if (cache != null)
                        cache[cacheKey] = profileMethodModel;
                }

                if (profileMethodModel == null)
                {
                    // FKF543: compatible profile method failed extraction — nothing is inherited from it
                    diagnostics.Add(DiagnosticInfo.Create(
                        ForgeDiagnostics.IncludesProfileMethodFailed,
                        GetSafeLocation(method),
                        profileMethod.Name,
                        profileFqn));
                    continue;
                }

                var profileMappers = ForgeMatching.GetMappers(profileMethod);

                // Merge assignments, adjusting source parameter name
                foreach (var assignment in profileMethodModel.Assignments)
                {
                    if (seenDestNames.Contains(assignment.DestMemberName))
                    {
                        if (localDestNames.Contains(assignment.DestMemberName))
                        {
                            // FKF537: Local assignment shadows inherited
                            diagnostics.Add(DiagnosticInfo.Create(
                                ForgeDiagnostics.IncludesAssignmentShadowed,
                                GetSafeLocation(method),
                                assignment.DestMemberName,
                                profileFqn));
                        }
                        else
                        {
                            // FKF542: Diamond dedup — already inherited from a prior profile class
                            diagnostics.Add(DiagnosticInfo.Create(
                                ForgeDiagnostics.IncludesDiamondDedup,
                                GetSafeLocation(method),
                                assignment.DestMemberName,
                                profileFqn));
                        }
                        continue;
                    }

                    seenDestNames.Add(assignment.DestMemberName);

                    // FKF539: Destination member does not exist on the consuming dest type
                    if (!consumingDestMembers.Contains(assignment.DestMemberName))
                    {
                        diagnostics.Add(DiagnosticInfo.Create(
                            ForgeDiagnostics.IncludesDestMemberNotFound,
                            GetSafeLocation(method),
                            assignment.DestMemberName,
                            profileFqn,
                            destType.Name));
                        continue;
                    }

                    // FKF540: Constructor already handles this member
                    if (constructorUsedKeys.Contains(assignment.DestMemberName))
                    {
                        diagnostics.Add(DiagnosticInfo.Create(
                            ForgeDiagnostics.IncludesConstructorHandlesMember,
                            GetSafeLocation(method),
                            assignment.DestMemberName,
                            profileFqn,
                            destType.Name));
                        continue;
                    }

                    // FKF541: Init-only assignment skipped in update method
                    if (isUpdate && assignment.IsInitOnly)
                    {
                        diagnostics.Add(DiagnosticInfo.Create(
                            ForgeDiagnostics.IncludesInitOnlyInUpdateSkipped,
                            GetSafeLocation(method),
                            assignment.DestMemberName,
                            profileFqn));
                        continue;
                    }

                    // FKF547: the profile mappers the assignment calls, renamed to the consuming method's mappers
                    var mapperRenames = new Dictionary<string, string>();
                    TypeMapper? missingMapper = null;
                    foreach (var profileMapper in profileMappers)
                    {
                        if (!CallsMapper(assignment, profileMapper.Name)) continue;
                        var consumingMapper = ForgeMatching.FindConsumingMapper(profileMapper, consumingMappers);
                        if (consumingMapper == null) { missingMapper = profileMapper; break; }
                        mapperRenames[profileMapper.Name] = consumingMapper.Name;
                    }
                    if (missingMapper != null)
                    {
                        // Not inherited from this profile: a later profile's assignment may still claim the member
                        seenDestNames.Remove(assignment.DestMemberName);
                        diagnostics.Add(DiagnosticInfo.Create(
                            ForgeDiagnostics.IncludesProfileMapperMissing,
                            GetSafeLocation(method),
                            assignment.DestMemberName,
                            profileMethod.Name,
                            profileFqn,
                            missingMapper.Name,
                            missingMapper.From.ToDisplayString(),
                            missingMapper.To.ToDisplayString(),
                            method.Name));
                        continue;
                    }
                    foreach (var renamed in mapperRenames.Values)
                        usedMappers.Add(renamed);

                    // Recheck init-only status against the consuming dest type (may differ from profile dest)
                    var adjustedInitOnly = assignment.IsInitOnly;
                    if (destType is INamedTypeSymbol destNamed)
                        adjustedInitOnly = IsInitOnlyMember(destNamed, assignment.DestMemberName.ToLowerInvariant());

                    // The profile's temporaries become the consuming method's (they differ when a parameter of one
                    // of the methods is named like the other's), then the source parameter name is substituted
                    var adjustedExpr = RenameTemporaries(assignment.SourceExpression, profileMethod, method);
                    var profileParamName = ForgeMatching.EscapeIdentifier(profileMethod.Parameters[0].Name);
                    if (profileParamName != srcParamName)
                    {
                        adjustedExpr = SubstituteParam(adjustedExpr, profileParamName, srcParamName);
                    }

                    // Qualify nested forge method names from the profile class.
                    // When the profile method calls a local method (e.g., "ToAddressDto(source.Home)"),
                    // that name won't resolve in the consuming class. Qualify it with the profile
                    // class's fully qualified name so the generated code compiles.
                    var adjustedNestedMethodName = assignment.NestedForgeMethodName;
                    var adjustedCollectionElementMethod = assignment.CollectionElementForgeMethod;
                    var profileFqnQualified = profileSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

                    if (adjustedNestedMethodName != null && !adjustedNestedMethodName.Contains("."))
                    {
                        adjustedNestedMethodName = $"{profileFqnQualified}.{adjustedNestedMethodName}";
                        // Also qualify the method call in the source expression
                        adjustedExpr = SubstituteParam(adjustedExpr, assignment.NestedForgeMethodName, adjustedNestedMethodName);
                    }
                    if (adjustedCollectionElementMethod != null && mapperRenames.TryGetValue(adjustedCollectionElementMethod, out var elementMapper))
                    {
                        // A collection element mapped by a profile mapper: the consuming method's mapper, unqualified
                        adjustedCollectionElementMethod = elementMapper;
                    }
                    else if (adjustedCollectionElementMethod != null && !adjustedCollectionElementMethod.Contains("."))
                    {
                        adjustedCollectionElementMethod = $"{profileFqnQualified}.{adjustedCollectionElementMethod}";
                        // Also qualify in the source expression
                        adjustedExpr = SubstituteParam(adjustedExpr, assignment.CollectionElementForgeMethod!, adjustedCollectionElementMethod);
                    }

                    // Qualify condition method name from profile class (same logic as nested forge methods)
                    var adjustedConditionMethod = assignment.ConditionMethodName;
                    if (adjustedConditionMethod != null && !adjustedConditionMethod.Contains("."))
                    {
                        adjustedConditionMethod = $"{profileFqnQualified}.{adjustedConditionMethod}";
                    }

                    // Profile mapper calls become calls to the consuming method's mappers (after the parameter
                    // substitution, which only touches member accesses: a mapper is always called)
                    adjustedExpr = RenameMapperCalls(adjustedExpr, mapperRenames);

                    // Create adjusted assignment with substituted parameter name
                    inheritedAssignments.Add(new MemberAssignmentModel(
                        destMemberName: assignment.DestMemberName,
                        sourceExpression: adjustedExpr,
                        ignoreIfNull: assignment.IgnoreIfNull,
                        nullCheckExpression: assignment.NullCheckExpression != null
                            ? SubstituteParam(assignment.NullCheckExpression, profileParamName, srcParamName)
                            : null,
                        isInitOnly: adjustedInitOnly,
                        expressionAssignment: assignment.ExpressionAssignment != null
                            ? RenameMapperCalls(SubstituteParam(RenameTemporaries(assignment.ExpressionAssignment, profileMethod, method), profileParamName, srcParamName), mapperRenames)
                            : null,
                        nestedForgeMethodName: adjustedNestedMethodName,
                        nestedForgeSourceAccessor: assignment.NestedForgeSourceAccessor != null
                            ? SubstituteParam(assignment.NestedForgeSourceAccessor, profileParamName, srcParamName)
                            : null,
                        nestedForgeSourceIsRefType: assignment.NestedForgeSourceIsRefType,
                        collectionElementForgeMethod: adjustedCollectionElementMethod,
                        collectionSourceAccessor: assignment.CollectionSourceAccessor != null
                            ? SubstituteParam(assignment.CollectionSourceAccessor, profileParamName, srcParamName)
                            : null,
                        collectionMaterializer: assignment.CollectionMaterializer,
                        collectionSourceIsRefType: assignment.CollectionSourceIsRefType,
                        nestedForgeNullFallback: assignment.NestedForgeNullFallback,
                        ignoreIfDefault: assignment.IgnoreIfDefault,
                        conditionMethodName: adjustedConditionMethod,
                        conditionArgumentType: assignment.ConditionArgumentType,
                        sourceMemberName: assignment.SourceMemberName,
                        sourceMemberType: assignment.SourceMemberType));
                }
            }

        }

        // Prepend inherited assignments before local ones (base first, derived second)
        var merged = new List<MemberAssignmentModel>(inheritedAssignments.Count + localAssignments.Count);
        merged.AddRange(inheritedAssignments);
        merged.AddRange(localAssignments);

        return (merged, diagnostics, compatibleProfiles, usedMappers);
    }

    private static Regex MapperCallPattern(IEnumerable<string> names)
        => new Regex($@"(?<![\w.@])({string.Join("|", names.Select(Regex.Escape))})(?=\s*\()");

    /// <summary>True when a profile assignment calls the mapper parameter <paramref name="mapperName"/>.</summary>
    private static bool CallsMapper(MemberAssignmentModel assignment, string mapperName)
    {
        if (assignment.CollectionElementForgeMethod == mapperName)
            return true;
        var pattern = MapperCallPattern(new[] { mapperName });
        return pattern.IsMatch(assignment.SourceExpression) ||
               (assignment.ExpressionAssignment != null && pattern.IsMatch(assignment.ExpressionAssignment));
    }

    /// <summary>Renames every call of a mapper in <paramref name="renames"/>, all at once (so names can swap).</summary>
    private static string RenameMapperCalls(string expr, Dictionary<string, string> renames)
        => renames.Count == 0 ? expr : MapperCallPattern(renames.Keys).Replace(expr, m => renames[m.Value]);

    /// <summary>
    /// Extracts ForgeUses FQNs from a profile class symbol for use during profile method extraction.
    /// This allows profile classes to use [ForgeUses] for nested forge discovery.
    /// </summary>
    private static IReadOnlyList<string> ExtractIncludedForgeClassesForProfile(
        INamedTypeSymbol profileClass,
        Microsoft.CodeAnalysis.Compilation compilation)
    {
        var forgeUsesAttr = profileClass.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeUsesAttribute");

        if (forgeUsesAttr == null)
            return Array.Empty<string>();

        var fqns = new List<string>();
        if (forgeUsesAttr.ConstructorArguments.Length > 0)
        {
            var arg = forgeUsesAttr.ConstructorArguments[0];
            if (arg.Kind == TypedConstantKind.Array)
            {
                foreach (var typeValue in arg.Values)
                {
                    if (typeValue.Value is INamedTypeSymbol includedType)
                        fqns.Add(includedType.ToDisplayString());
                }
            }
        }

        return fqns;
    }

    /// <summary>
    /// Detects classes with [ForgeIncludes] but missing [Forge] attribute.
    /// Returns a diagnostic if the class has [ForgeIncludes] but no [Forge], otherwise null.
    /// </summary>
    private static DiagnosticInfo? DetectForgeIncludesMissingForge(
        GeneratorAttributeSyntaxContext ctx,
        System.Threading.CancellationToken ct)
    {
        var type = ctx.TargetSymbol as INamedTypeSymbol;
        if (type is null) return null;

        var hasForgeAttr = type.GetAttributes()
            .Any(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeAttribute");

        if (hasForgeAttr) return null;

        return DiagnosticInfo.Create(
            ForgeDiagnostics.ForgeIncludesMissingForgeAttribute,
            type.Locations.FirstOrDefault(),
            type.Name);
    }
}
