using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using FreakyKit.Forge.Diagnostics;
using FreakyKit.Forge.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace FreakyKit.Forge.Analyzers;

/// <summary>
/// Roslyn diagnostic analyzer for FreakyKit.Forge.
/// Enforces all forge rules and emits diagnostics. Does not generate source.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ForgeAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    /// Declares all diagnostics that this analyzer can report. Note: Some diagnostics (e.g., FKF530, FKF532)
    /// are declared here for completeness but are only emitted by the source generator during code generation,
    /// not by the analyzer during static analysis. This is because they require full type resolution and
    /// member availability that is only available during the generator's compilation pass.
    /// </summary>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(
            ForgeDiagnostics.ExplicitModeActivated,
            ForgeDiagnostics.MethodIgnoredInExplicitMode,
            ForgeDiagnostics.PrivateMethodIgnored,
            ForgeDiagnostics.PrivateVisibilityEnabled,
            ForgeDiagnostics.ForgeMethodDeclaresBody,
            ForgeDiagnostics.ForgeMethodImplementedByHand,
            ForgeDiagnostics.ForgeMethodInvalidShape,
            ForgeDiagnostics.MemberNotAccessible,
            ForgeDiagnostics.ForgeMethodNameOverloaded,
            ForgeDiagnostics.UpdateModeActivated,
            ForgeDiagnostics.UpdateDestinationNoSettableMembers,
            ForgeDiagnostics.FieldIgnored,
            ForgeDiagnostics.FieldsEnabled,
            ForgeDiagnostics.DestinationMemberMissing,
            ForgeDiagnostics.SourceMemberUnused,
            ForgeDiagnostics.StrictDestinationMemberMissing,
            ForgeDiagnostics.StrictReadOnlyDestinationMember,
            ForgeDiagnostics.StrictSourceMemberUnused,
            ForgeDiagnostics.IncompatibleMemberTypes,
            ForgeDiagnostics.NestedForgingDisabled,
            ForgeDiagnostics.ConstructorAmbiguity,
            ForgeDiagnostics.MissingConstructorParameter,
            ForgeDiagnostics.NoViableConstructor,
            ForgeDiagnostics.MemberIgnored,
            ForgeDiagnostics.NullableValueTypeMapping,
            ForgeDiagnostics.NullableMappingApplied,
            ForgeDiagnostics.EnumCastMapping,
            ForgeDiagnostics.EnumNameMapping,
            ForgeDiagnostics.EnumMemberMissing,
            ForgeDiagnostics.CustomMemberMapping,
            ForgeDiagnostics.ForgeMapTargetNotFound,
            ForgeDiagnostics.DuplicateForgeMapTarget,
            ForgeDiagnostics.FlattenedMapping,
            ForgeDiagnostics.BeforeHookDetected,
            ForgeDiagnostics.AfterHookDetected,
            ForgeDiagnostics.CollectionMapping,
            ForgeDiagnostics.ConverterUsed,
            ForgeDiagnostics.InvalidConverterSignature,
            ForgeDiagnostics.ZeroMembersMapped,
            ForgeDiagnostics.ReadOnlyDestinationMember,
            ForgeDiagnostics.WriteOnlySourceMember,
            ForgeDiagnostics.MemberBothIgnoredAndMapped,
            ForgeDiagnostics.ForgeClassNotStatic,
            ForgeDiagnostics.ForgeClassNotPartial,
            ForgeDiagnostics.ForgeOnNonClassType,
            ForgeDiagnostics.FlatteningEnabledNoMatchFound,
            ForgeDiagnostics.ForgeMapSelfReference,
            ForgeDiagnostics.DuplicateConverterForTypePair,
            ForgeDiagnostics.DestinationTypeNotInstantiable,
            ForgeDiagnostics.ExpressionIncompatibleWithUpdate,
            ForgeDiagnostics.ExpressionIgnoresHooks,
            ForgeDiagnostics.ExpressionMemberExcluded,
            ForgeDiagnostics.ExpressionNestedCycle,
            ForgeDiagnostics.ExpressionDeepNesting,
            ForgeDiagnostics.ExpressionPropertyNotGenerated,
            ForgeDiagnostics.SameTypeCollectionShared,
            ForgeDiagnostics.SameTypeReferenceShared,
            ForgeDiagnostics.ShareReferenceConflict,
            ForgeDiagnostics.AmbiguousFlatteningAutoResolved,
            ForgeDiagnostics.DeepFlatteningDetected,
            ForgeDiagnostics.FlatteningDepthLimitExceeded,
            ForgeDiagnostics.FlatteningTypeMismatch,
            ForgeDiagnostics.PolymorphicMethodNotFound,
            ForgeDiagnostics.PolymorphicReturnTypeMismatch,
            ForgeDiagnostics.PolymorphicSourceTypeMismatch,
            ForgeDiagnostics.PolymorphicUnreachablePattern,
            ForgeDiagnostics.PolymorphicIncompatibleOptions,
            ForgeDiagnostics.PolymorphicExpressionNotSupported,
            ForgeDiagnostics.PolymorphicDuplicateSourceType,
            ForgeDiagnostics.ForgePolymorphicWithoutForgeClass,
            ForgeDiagnostics.PolymorphicInvalidArguments,
            ForgeDiagnostics.LossyImplicitConversion,
            ForgeDiagnostics.UnsupportedForgeMethodType,
            ForgeDiagnostics.IncludesForgeClassNotFound,
            ForgeDiagnostics.IncludesClassNotForge,
            ForgeDiagnostics.CircularForgeIncludesProfile,
            ForgeDiagnostics.IncludesNoCompatibleMethod,
            ForgeDiagnostics.IncludesAssignmentShadowed,
            ForgeDiagnostics.ForgeIncludesMissingForgeAttribute,
            ForgeDiagnostics.IncludesDestMemberNotFound,
            ForgeDiagnostics.IncludesConstructorHandlesMember,
            ForgeDiagnostics.IncludesInitOnlyInUpdateSkipped,
            ForgeDiagnostics.IncludesDiamondDedup,
            ForgeDiagnostics.IncludesProfileMethodFailed
        );

    /// <summary>
    /// Diagnostics owned by the source generator. The generator must detect these to decide whether to
    /// generate (and it reports them), so the analyzer reporting them too would show every one twice.
    /// The analyzer still evaluates the same conditions for its own control flow but never reports these.
    /// Every diagnostic has exactly one owner; <c>DiagnosticOwnershipTests</c> enforces no overlap.
    /// </summary>
    internal static readonly ImmutableHashSet<string> GeneratorOwnedIds = ImmutableHashSet.Create(
        "FKF030", "FKF040", "FKF041", "FKF105",
        "FKF200", "FKF201", "FKF203",
        "FKF400", "FKF401",
        "FKF500", "FKF501", "FKF502", "FKF503",
        "FKF545", "FKF546",
        "FKF800", "FKF801", "FKF802", "FKF803", "FKF804", "FKF805", "FKF806");

    private static void Report(SymbolAnalysisContext context, Diagnostic diagnostic)
    {
        if (GeneratorOwnedIds.Contains(diagnostic.Id)) return;
        context.ReportDiagnostic(diagnostic);
    }

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeNamedType, SymbolKind.NamedType);
    }

    private static void AnalyzeNamedType(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;

        var forgeClassAttr = GetForgeClassAttribute(type);
        if (forgeClassAttr is null) return;

        // FKF005: [Forge] on non-class types
        if (type.TypeKind != TypeKind.Class)
        {
            var loc005 = type.Locations.FirstOrDefault();
            if (loc005 != null)
                Report(context, Diagnostic.Create(ForgeDiagnostics.ForgeOnNonClassType, loc005, type.Name));
            return;
        }

        // FKF003: forge class must be static
        if (!type.IsStatic)
        {
            var loc003 = type.Locations.FirstOrDefault();
            if (loc003 != null)
                Report(context, Diagnostic.Create(ForgeDiagnostics.ForgeClassNotStatic, loc003, type.Name));
            return;
        }

        // FKF004: forge class must be partial
        if (!IsPartialClass(type, context.CancellationToken))
        {
            var loc004 = type.Locations.FirstOrDefault();
            if (loc004 != null)
                Report(context, Diagnostic.Create(ForgeDiagnostics.ForgeClassNotPartial, loc004, type.Name));
            return;
        }

        var mode = GetForgeMode(forgeClassAttr);
        var includePrivate = GetIncludePrivateMethods(forgeClassAttr);

        // FKF001: explicit mode activated
        if (mode == ForgeMode.Explicit)
        {
            var classLocation = type.Locations.FirstOrDefault();
            if (classLocation != null)
            {
                Report(context, Diagnostic.Create(
                    ForgeDiagnostics.ExplicitModeActivated,
                    classLocation,
                    type.Name));
            }
        }

        // FKF011: private visibility enabled
        if (includePrivate)
        {
            var classLocation = type.Locations.FirstOrDefault();
            if (classLocation != null)
            {
                Report(context, Diagnostic.Create(
                    ForgeDiagnostics.PrivateVisibilityEnabled,
                    classLocation,
                    type.Name));
            }
        }

        // FKF020: detect partial method implementations that have a body.
        // (User wrote a body on what should be a bodyless forge declaration.)
        // These appear as methods where IsPartialDefinition = false and the
        // syntax has both the `partial` modifier AND a block/expression body.
        // Methods from source-generator output (*.g.cs files) are skipped —
        // they ARE the expected implementations.
        foreach (var impl in type.GetMembers()
            .OfType<IMethodSymbol>()
            .Where(m => m.IsStatic && !m.IsPartialDefinition && m.PartialDefinitionPart == null))
        {
            // Skip methods that originate from generated files (e.g. *.g.cs from a source generator)
            bool inGeneratedFile = false;
            foreach (var syntaxRef in impl.DeclaringSyntaxReferences)
            {
                var fp = syntaxRef.SyntaxTree.FilePath;
                if (fp != null && fp.EndsWith(".g.cs", System.StringComparison.OrdinalIgnoreCase))
                {
                    inGeneratedFile = true;
                    break;
                }
            }
            if (inGeneratedFile) continue;

            // Use syntax to confirm this has `partial` keyword + body
            bool hasPartialWithBody = false;
            foreach (var syntaxRef in impl.DeclaringSyntaxReferences)
            {
                var sNode = syntaxRef.GetSyntax(context.CancellationToken);
                if (sNode is MethodDeclarationSyntax mds2 &&
                    mds2.Modifiers.Any(SyntaxKind.PartialKeyword) &&
                    (mds2.Body != null || mds2.ExpressionBody != null))
                {
                    hasPartialWithBody = true;
                    break;
                }
            }
            if (!hasPartialWithBody) continue;

            bool hasForgeAttr = HasForgeAttribute(impl);
            bool looksLikeForgeShape = ForgeMatching.GetSignatureShapeViolation(impl) == null;
            if (!looksLikeForgeShape && !hasForgeAttr) continue;

            // Void OnBefore*/OnAfter* methods are hooks, not forge methods (the generator skips them
            // the same way). A bodied hook without a declaration is a plain C# error (CS0759); calling
            // it "a forge method with a body" would be wrong.
            if (!hasForgeAttr && impl.ReturnsVoid &&
                (impl.Name.StartsWith("OnBefore") || impl.Name.StartsWith("OnAfter")))
                continue;

            var loc = impl.Locations.FirstOrDefault();
            if (loc != null)
            {
                Report(context, Diagnostic.Create(
                    ForgeDiagnostics.ForgeMethodDeclaresBody,
                    loc,
                    impl.Name));
            }
        }

        // FKF221: validate [ForgeConverter] method signatures
        // Private converters on the same class are allowed; public/internal filtering is for cross-class imports (handled by generator)
        foreach (var member in type.GetMembers().OfType<IMethodSymbol>())
        {
            bool hasConverterAttr = member.GetAttributes()
                .Any(a => IsForgeAttribute(a, "FreakyKit.Forge.ForgeConverterAttribute"));
            if (!hasConverterAttr) continue;

            string? reason = null;
            if (!member.IsStatic)
                reason = "must be static";
            else if (member.ReturnsVoid)
                reason = "must have a non-void return type";
            else if (member.TypeParameters.Length > 0)
                reason = "must not be generic";
            else if (member.Parameters.Length != 1)
                reason = $"must have exactly one parameter (found {member.Parameters.Length})";

            if (reason != null)
            {
                var loc = member.Locations.FirstOrDefault();
                if (loc != null)
                {
                    Report(context, Diagnostic.Create(
                        ForgeDiagnostics.InvalidConverterSignature,
                        loc,
                        member.Name,
                        reason));
                }
            }
        }

        // FKF222: duplicate [ForgeConverter] for the same type pair
        var convertersByTypePair = new Dictionary<(string, string), List<IMethodSymbol>>();
        foreach (var member in type.GetMembers().OfType<IMethodSymbol>())
        {
            bool hasConverterAttr = member.GetAttributes()
                .Any(a => IsForgeAttribute(a, "FreakyKit.Forge.ForgeConverterAttribute"));
            if (!hasConverterAttr) continue;
            // Only count valid converters (invalid ones are already flagged by FKF221)
            if (!member.IsStatic || member.ReturnsVoid || member.TypeParameters.Length > 0 || member.Parameters.Length != 1)
                continue;
            // Include all accessible converters, including private ones on the same class

            // Same key as converter lookup: `string` and `string?` are one type pair
            var pairKey = (ForgeMatching.TypeIdentity(member.Parameters[0].Type), ForgeMatching.TypeIdentity(member.ReturnType));
            if (!convertersByTypePair.TryGetValue(pairKey, out var bucket))
            {
                bucket = new List<IMethodSymbol>();
                convertersByTypePair[pairKey] = bucket;
            }
            bucket.Add(member);
        }
        foreach (var kvp in convertersByTypePair)
        {
            if (kvp.Value.Count > 1)
            {
                foreach (var m in kvp.Value)
                {
                    var loc = m.Locations.FirstOrDefault();
                    if (loc != null)
                        Report(context, Diagnostic.Create(
                            ForgeDiagnostics.DuplicateConverterForTypePair,
                            loc,
                            type.Name,
                            kvp.Key.Item1,
                            kvp.Key.Item2));
                }
            }
        }

        // Collect all candidate forge methods in this class
        var methods = type.GetMembers()
            .OfType<IMethodSymbol>()
            .Where(m => m.IsStatic && m.IsPartialDefinition)
            .ToList();

        var forgeMethodsByName = new Dictionary<string, List<IMethodSymbol>>();

        foreach (var method in methods)
        {
            bool hasForgeAttr = HasForgeAttribute(method);
            bool isCandidate = IsForgeMethodCandidate(method);

            if (!isCandidate && !hasForgeAttr)
                continue;

            // A declaration with a hand-written implementation part is never generated (same rule as the
            // generator, which skips it). With [ForgeMethod] the body contradicts the attribute: FKF020 on the
            // body. Otherwise, in implicit mode, FKF022 says why it isn't generated. Hooks (void OnBefore*/OnAfter*)
            // are meant to be hand-written, and explicit mode only generates [ForgeMethod] methods anyway.
            var handWritten = ForgeMatching.GetHandWrittenImplementation(method);
            if (handWritten != null)
            {
                if (hasForgeAttr)
                {
                    var bodyLoc = handWritten.Locations.FirstOrDefault();
                    if (bodyLoc != null)
                        Report(context, Diagnostic.Create(ForgeDiagnostics.ForgeMethodDeclaresBody, bodyLoc, method.Name));
                }
                else if (mode == ForgeMode.Implicit && !IsHookName(method))
                {
                    var loc022 = method.Locations.FirstOrDefault();
                    if (loc022 != null)
                        Report(context, Diagnostic.Create(ForgeDiagnostics.ForgeMethodImplementedByHand, loc022, method.Name));
                }
                continue;
            }

            // Hooks (void OnBefore*/OnAfter*, generic ones included: a generic OnAfter hook has the generic update
            // shape) are called by forge methods, not forge methods themselves. The generator skips them before its
            // explicit-mode and private filters, so FKF002/FKF010 don't apply to them.
            if (!hasForgeAttr && IsHookName(method))
                continue;

            // In explicit mode: methods without [Forge] get FKF002
            if (mode == ForgeMode.Explicit && !hasForgeAttr && isCandidate)
            {
                var loc = method.Locations.FirstOrDefault();
                if (loc != null)
                {
                    Report(context, Diagnostic.Create(
                        ForgeDiagnostics.MethodIgnoredInExplicitMode,
                        loc,
                        method.Name,
                        type.Name));
                }
                continue;
            }

            // Private methods
            if (method.DeclaredAccessibility == Accessibility.Private && !includePrivate)
            {
                var loc = method.Locations.FirstOrDefault();
                if (loc != null)
                {
                    Report(context, Diagnostic.Create(
                        ForgeDiagnostics.PrivateMethodIgnored,
                        loc,
                        method.Name,
                        type.Name));
                }
                continue;
            }

            // Only valid forge methods reach here — must be static partial, right shape
            if (!isCandidate) continue;

            if (!forgeMethodsByName.TryGetValue(method.Name, out var bucket))
            {
                bucket = new List<IMethodSymbol>();
                forgeMethodsByName[method.Name] = bucket;
            }
            bucket.Add(method);
        }

        // FKF030: overloaded forge method names
        var overloadedNames = new List<string>();
        foreach (var kvp in forgeMethodsByName)
        {
            if (kvp.Value.Count > 1)
            {
                foreach (var m in kvp.Value)
                {
                    var loc = m.Locations.FirstOrDefault();
                    if (loc != null)
                    {
                        Report(context, Diagnostic.Create(
                            ForgeDiagnostics.ForgeMethodNameOverloaded,
                            loc,
                            kvp.Key,
                            type.Name));
                    }
                }
                overloadedNames.Add(kvp.Key);
            }
        }
        foreach (var name in overloadedNames)
            forgeMethodsByName.Remove(name);

        // Analyze each valid forge method
        foreach (var bucket in forgeMethodsByName.Values)
        {
            var method = bucket[0];
            AnalyzeForgeMethod(context, method, type);
        }
    }

    private static void AnalyzeForgeMethod(SymbolAnalysisContext context, IMethodSymbol method, INamedTypeSymbol forgeClass)
    {
        // ── Polymorphic dispatch detection ───────────────────────────────────
        var polymorphicAttrs = method.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgePolymorphicAttribute")
            .ToList();

        // Polymorphic dispatch methods map no members. Their diagnostics (FKF800–FKF806) are generator-owned:
        // the generator resolves the dispatch targets and reports them.
        if (polymorphicAttrs.Count > 0)
            return;

        // Detect update vs create shape
        bool isUpdate = ForgeMatching.IsUpdateShape(method);

        INamedTypeSymbol? sourceType;
        INamedTypeSymbol? destType;

        if (isUpdate)
        {
            sourceType = method.Parameters[0].Type as INamedTypeSymbol;
            destType = method.Parameters[1].Type as INamedTypeSymbol;
        }
        else
        {
            // Create, or generic create (source plus Func mappers)
            if (method.ReturnsVoid || ForgeMatching.GetSignatureShapeViolation(method) != null) return;

            sourceType = method.Parameters[0].Type as INamedTypeSymbol;
            destType = method.ReturnType as INamedTypeSymbol;
        }

        if (sourceType is null || destType is null) return;

        // FKF040: update mode info
        if (isUpdate)
        {
            var loc = method.Locations.FirstOrDefault();
            if (loc != null)
            {
                Report(context, Diagnostic.Create(
                    ForgeDiagnostics.UpdateModeActivated,
                    loc,
                    method.Name));
            }
        }

        var forgeAttr = GetForgeAttribute(method);
        bool includeFields = forgeAttr != null && GetBoolProperty(forgeAttr, "ShouldIncludeFields");
        bool strictMapping = forgeAttr != null && GetBoolProperty(forgeAttr, "StrictMapping");

        // FKF401: fields enabled
        if (includeFields)
        {
            var loc = method.Locations.FirstOrDefault();
            if (loc != null)
            {
                Report(context, Diagnostic.Create(
                    ForgeDiagnostics.FieldsEnabled,
                    loc,
                    method.Name));
            }
        }

        // A create method between two collections or dictionaries is a projection: the generator maps elements /
        // values, never the collection types' own members (Count, Capacity, ...), so there's nothing member-wise to report
        if (!isUpdate && IsCollectionType(sourceType) && IsCollectionType(destType))
            return;

        // Collect source members
        var forgeAssembly = forgeClass.ContainingAssembly;
        // Generic forge methods: Func<TIn, TOut> mapper parameters map what only they can map
        var mappers = ForgeMatching.GetMappers(method);
        var sourceMembers = CollectMembers(sourceType, includeFields, context, method, isSourceSide: true, forgeAssembly: forgeAssembly);

        // Collect dest members
        var destMembers = CollectMembers(destType, includeFields, context, method, isSourceSide: false, forgeAssembly: forgeAssembly);

        if (isUpdate)
        {
            // FKF041 (generator-owned): the destination has nothing an update can assign. The generator
            // reports it and generates nothing, so there is nothing further to analyze. Same rule as the generator.
            bool hasSettable = destMembers.Keys.Any(key =>
                !ForgeMatching.IsReadOnlyMember(destType, key, forgeAssembly) &&
                !ForgeMatching.IsInitOnlyMember(destType, key, forgeAssembly));
            if (!hasSettable)
                return;
        }

        // The constructor the generator will call (shared selection). Construction diagnostics (FKF500–FKF503)
        // are generator-owned; the analyzer only needs which members and source members it covers.
        var construction = isUpdate
            ? new ConstructorSelection(ConstructionOutcome.Parameterless)
            : ForgeMatching.SelectConstructor(destType, sourceMembers, forgeAssembly, mappers);

        // Analyze member matching
        AnalyzeMemberMatching(context, method, sourceType, destType, sourceMembers, destMembers, construction, forgeClass, strictMapping, mappers);
    }

    /// <summary>
    /// FKF100/FKF101/FKF107/FKF110/FKF111/FKF114/FKF202/FKF300 and FKF042/FKF043, from the per-member decisions the
    /// generator also uses (<see cref="ForgeMatching.DecideMember"/>), so the analyzer reports exactly what the
    /// generated code does. Members a <c>[ForgeIncludes]</c> profile assigns count as mapped.
    /// </summary>
    private static void AnalyzeMemberMatching(
        SymbolAnalysisContext context,
        IMethodSymbol forgeMethod,
        INamedTypeSymbol sourceType,
        INamedTypeSymbol destType,
        Dictionary<string, CollectedMember> sourceMembers,
        Dictionary<string, CollectedMember> destMembers,
        ConstructorSelection construction,
        INamedTypeSymbol forgeClass,
        bool strictMapping,
        IReadOnlyList<TypeMapper> mappers)
    {
        var options = ForgeMatching.ReadMatchOptions(forgeMethod);
        var matchedSourceKeys = new HashSet<string>();
        bool isCollectionProjection = IsCollectionType(sourceType) && IsCollectionType(destType);
        int matchedCount = 0;
        int flattenedCount = 0;
        // Converters and nested forge methods are also looked up on [ForgeUses] classes, as the generator does
        var forgeUsesClasses = ForgeMatching.GetForgeUsesClasses(forgeClass);
        var constructorBoundKeys = construction.BoundKeys();
        var sourceParamName = forgeMethod.Parameters[0].Name;
        var loc = forgeMethod.Locations.FirstOrDefault();

        // Source members the constructor reads (a [ForgeMap]-renamed parameter reads a member with another key)
        foreach (var binding in construction.Bindings)
            matchedSourceKeys.Add(binding.Source.Key);

        // Members a [ForgeIncludes] profile assigns, and the source members those assignments read
        var profile = ForgeMatching.CollectProfileAssignments(
            ForgeMatching.GetForgeIncludesClasses(forgeClass), sourceType, destType, constructorBoundKeys, options.IsUpdate, context.Compilation, mappers);
        // Destination members this method assigns itself: their own assignment wins over a profile's (FKF537), so
        // the source member the profile assignment would read is read only if something else reads it
        var locallyAssignedNames = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

        // FKF104: validate [ForgeMap] targets exist on counterpart type
        ValidateForgeMapTargets(context, forgeMethod, sourceType, destMembers, isSourceSide: true);
        ValidateForgeMapTargets(context, forgeMethod, destType, sourceMembers, isSourceSide: false);

        foreach (var destMember in destMembers.Values)
        {
            var key = destMember.Key;
            var decision = ForgeMatching.DecideMember(
                destMember, sourceType, destType, sourceMembers, constructorBoundKeys, options,
                forgeClass, forgeUsesClasses, context.Compilation, sourceParamName, mappers);

            if (decision.ReadSourceKey != null)
                matchedSourceKeys.Add(decision.ReadSourceKey);
            if (decision.Kind == MemberDecisionKind.Flattened ||
                (decision.Kind == MemberDecisionKind.Matched && decision.Pair!.Maps))
                locallyAssignedNames.Add(destMember.Name);

            switch (decision.Kind)
            {
                case MemberDecisionKind.ConstructorBound:
                    matchedCount++;
                    break;

                case MemberDecisionKind.ReadOnly:
                case MemberDecisionKind.InitOnlyInUpdate:
                    // FKF107 (info) or FKF114 (error in strict mode): read-only destination member that has a
                    // matching source member — the name matches but the member is never mapped
                    if (decision.Source != null && loc != null)
                        Report(context, Diagnostic.Create(
                            strictMapping ? ForgeDiagnostics.StrictReadOnlyDestinationMember : ForgeDiagnostics.ReadOnlyDestinationMember,
                            loc, destType.Name, MemberDisplayName(destType, key)));
                    break;

                case MemberDecisionKind.Flattened:
                    matchedCount++;
                    flattenedCount++;
                    break;

                case MemberDecisionKind.Unmatched:
                    if (profile.AssignedDestNames.Contains(destMember.Name))
                    {
                        matchedCount++;
                        break;
                    }
                    // FKF100 (warning) or FKF110 (error in strict mode)
                    if (loc != null)
                        Report(context, Diagnostic.Create(
                            strictMapping ? ForgeDiagnostics.StrictDestinationMemberMissing : ForgeDiagnostics.DestinationMemberMissing,
                            loc,
                            destType.Name,
                            MemberDisplayName(destType, key),
                            sourceType.Name));
                    break;

                case MemberDecisionKind.Matched:
                    matchedCount++;
                    // A profile assigns what this method can't map itself (the generator merges its assignment)
                    if (!decision.Pair!.Maps && profile.AssignedDestNames.Contains(destMember.Name))
                        break;
                    ReportPairDiagnostics(context, loc, destType, key, decision.Source!, destMember, decision.Pair!);
                    break;
            }
        }

        // Source members read by the profile assignments the generator keeps
        foreach (var kvp in profile.ReadSourceKeyByDestName)
        {
            if (!locallyAssignedNames.Contains(kvp.Key))
                matchedSourceKeys.Add(kvp.Value);
        }

        // Members only a profile maps still count towards FKF042
        foreach (var name in profile.AssignedDestNames)
        {
            if (!destMembers.Values.Any(m => string.Equals(m.Name, name, System.StringComparison.OrdinalIgnoreCase)))
                matchedCount++;
        }

        // FKF101 (warning) or FKF111 (error in strict mode)
        foreach (var srcKey in sourceMembers.Keys)
        {
            if (matchedSourceKeys.Contains(srcKey) || destMembers.ContainsKey(srcKey) || loc == null)
                continue;
            Report(context, Diagnostic.Create(
                strictMapping ? ForgeDiagnostics.StrictSourceMemberUnused : ForgeDiagnostics.SourceMemberUnused,
                loc,
                sourceType.Name,
                MemberDisplayName(sourceType, srcKey),
                destType.Name));
        }

        // FKF042: no members were matched at all (skip for collection projection methods)
        if (matchedCount == 0 && !isCollectionProjection && loc != null)
            Report(context, Diagnostic.Create(
                ForgeDiagnostics.ZeroMembersMapped, loc, forgeMethod.Name, sourceType.Name, destType.Name));

        // FKF043: AllowFlattening enabled but no members were matched via flattening
        if (options.AllowFlattening && flattenedCount == 0 && !isCollectionProjection && loc != null)
            Report(context, Diagnostic.Create(
                ForgeDiagnostics.FlatteningEnabledNoMatchFound, loc, forgeMethod.Name));
    }

    /// <summary>
    /// Analyzer-owned diagnostics for a matched member pair. Type mismatches (FKF200), nullable unwraps (FKF201)
    /// and lossy conversions (FKF203) are generator-owned.
    /// </summary>
    private static void ReportPairDiagnostics(
        SymbolAnalysisContext context, Location? loc, INamedTypeSymbol destType, string key,
        CollectedMember source, CollectedMember destination, PairDecision pair)
    {
        if (loc == null) return;
        switch (pair.Strategy)
        {
            case PairStrategy.Nullable when !pair.NullableUnwrap:
                // FKF202: T → T? mapping applied automatically
                Report(context, Diagnostic.Create(
                    ForgeDiagnostics.NullableMappingApplied, loc, key,
                    source.Type.ToDisplayString(), destination.Type.ToDisplayString()));
                break;

            case PairStrategy.NestedDisabled:
                // FKF300: a nested forge method would map the member (or its elements / values), but nested
                // forging is off — the generator skips it
                Report(context, Diagnostic.Create(
                    ForgeDiagnostics.NestedForgingDisabled, loc,
                    MemberDisplayName(destType, key),
                    pair.ViaElement ? source.Type.ToDisplayString() : source.Type.Name,
                    pair.ViaElement ? destination.Type.ToDisplayString() : destination.Type.Name));
                break;
        }
    }

    private static void ValidateForgeMapTargets(
        SymbolAnalysisContext context,
        IMethodSymbol forgeMethod,
        INamedTypeSymbol type,
        Dictionary<string, CollectedMember> counterpartMembers,
        bool isSourceSide)
    {
        for (var currentType = type; currentType != null; currentType = currentType.BaseType)
        {
            foreach (var member in currentType.GetMembers())
            {
                if (member.IsStatic || member.DeclaredAccessibility == Accessibility.Private) continue;

                string? mapName = null;
                string memberName = "";

                if (member is IPropertySymbol prop && !prop.IsIndexer)
                {
                    mapName = GetForgeMapName(prop);
                    memberName = prop.Name;
                }
                else if (member is IFieldSymbol field)
                {
                    mapName = GetForgeMapName(field);
                    memberName = field.Name;
                }

                if (mapName == null) continue;

                var mapKey = mapName.ToLowerInvariant();
                if (!counterpartMembers.ContainsKey(mapKey))
                {
                    var loc = forgeMethod.Locations.FirstOrDefault();
                    if (loc != null)
                        Report(context, Diagnostic.Create(
                            ForgeDiagnostics.ForgeMapTargetNotFound,
                            loc,
                            memberName, type.Name, mapName));
                }
            }
        }
    }

    // ─── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Member map for one side of a mapping, from the shared <see cref="ForgeMatching.CollectMembers"/>
    /// (the generator reads the same decisions). Reports the per-member diagnostics for members declared
    /// on the type itself: FKF102, FKF103, FKF108, FKF109, FKF112 (and FKF105/FKF400, which are
    /// generator-owned and dropped by <see cref="Report"/>).
    /// </summary>
    private static Dictionary<string, CollectedMember> CollectMembers(
        INamedTypeSymbol type,
        bool includeFields,
        SymbolAnalysisContext context,
        IMethodSymbol forgeMethod,
        bool isSourceSide = true,
        IAssemblySymbol? forgeAssembly = null)
    {
        var collection = ForgeMatching.CollectMembers(type, includeFields, isSourceSide, forgeAssembly);
        var methodLoc = forgeMethod.Locations.FirstOrDefault();

        Location? MemberLoc(ISymbol member) => member.Locations.FirstOrDefault(l => l.IsInSource) ?? methodLoc;

        void ReportAt(Location? loc, DiagnosticDescriptor descriptor, params object[] args)
        {
            if (loc != null)
                Report(context, Diagnostic.Create(descriptor, loc, args));
        }

        // FKF109 is about the attributes, not the side: [ForgeIgnore] of any side plus [ForgeMap].
        void ReportBothIgnoredAndMapped(ISymbol member, string? mapName)
        {
            if (mapName != null && HasIgnoreAttribute(member))
                ReportAt(MemberLoc(member), ForgeDiagnostics.MemberBothIgnoredAndMapped, member.Name, type.Name);
        }

        void ReportForgeMap(ISymbol member, string? mapName)
        {
            if (mapName == null) return;
            // FKF103: custom member mapping via [ForgeMap]
            ReportAt(methodLoc, ForgeDiagnostics.CustomMemberMapping, member.Name, type.Name, mapName);
            // FKF112: [ForgeMap] target is the member's own name — no-op
            if (string.Equals(mapName, member.Name, System.StringComparison.OrdinalIgnoreCase))
                ReportAt(MemberLoc(member), ForgeDiagnostics.ForgeMapSelfReference, member.Name, type.Name, mapName);
        }

        foreach (var skip in collection.Skipped)
        {
            if (!skip.IsDeclaredOnType || skip.Reason == MemberSkipReason.Inaccessible) continue;

            ReportBothIgnoredAndMapped(skip.Symbol, skip.MapName);

            switch (skip.Reason)
            {
                case MemberSkipReason.Ignored:
                    // FKF102: member excluded via [ForgeIgnore]
                    ReportAt(methodLoc, ForgeDiagnostics.MemberIgnored, skip.Name, type.Name);
                    break;
                case MemberSkipReason.NoReadableGetter:
                    // FKF108: source member getter absent or inaccessible to generated code
                    ReportAt(methodLoc, ForgeDiagnostics.WriteOnlySourceMember, type.Name, skip.Name);
                    break;
                case MemberSkipReason.FieldsExcluded:
                    // FKF400: field ignored
                    ReportAt(methodLoc, ForgeDiagnostics.FieldIgnored, skip.Name, type.Name);
                    break;
                case MemberSkipReason.DuplicateKey:
                    ReportForgeMap(skip.Symbol, skip.MapName);
                    // FKF105: duplicate [ForgeMap] target
                    ReportAt(methodLoc, ForgeDiagnostics.DuplicateForgeMapTarget, skip.Key, skip.Name, type.Name);
                    break;
            }
        }

        foreach (var member in collection.Members.Values)
        {
            if (!member.IsDeclaredOnType) continue;
            ReportBothIgnoredAndMapped(member.Symbol, member.MapName);
            ReportForgeMap(member.Symbol, member.MapName);
        }

        return collection.Members;
    }

    private static bool IsCollectionType(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol) return true;
        if (type is INamedTypeSymbol named && named.IsGenericType)
        {
            if (named.TypeArguments.Length == 1)
            {
                foreach (var iface in named.AllInterfaces)
                {
                    if (iface.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.IEnumerable<T>")
                        return true;
                }
                if (named.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.IEnumerable<T>")
                    return true;
            }
            // Dictionary types (2 type args) are also handled by the generator
            if (named.TypeArguments.Length == 2)
            {
                var def = named.OriginalDefinition.ToDisplayString();
                if (def == "System.Collections.Generic.Dictionary<TKey, TValue>" ||
                    def == "System.Collections.Generic.IDictionary<TKey, TValue>" ||
                    def == "System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>")
                    return true;
            }
        }
        return false;
    }

    private static bool IsForgeMethodCandidate(IMethodSymbol method) => ForgeMatching.IsForgeMethodShape(method);

    /// <summary>Void <c>OnBefore*</c>/<c>OnAfter*</c> methods are hooks the forge methods call, not forge methods.</summary>
    private static bool IsHookName(IMethodSymbol method)
        => method.ReturnsVoid && (method.Name.StartsWith("OnBefore") || method.Name.StartsWith("OnAfter"));

    private static bool IsPartialClass(INamedTypeSymbol type, System.Threading.CancellationToken ct)
    {
        foreach (var syntaxRef in type.DeclaringSyntaxReferences)
        {
            var syntax = syntaxRef.GetSyntax(ct);
            if (syntax is ClassDeclarationSyntax cds)
            {
                if (cds.Modifiers.Any(SyntaxKind.PartialKeyword))
                    return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The declared name of the member behind a normalized lookup key (lowercased, [ForgeMap]-renamed),
    /// for diagnostic messages. Falls back to the key if no member matches.
    /// </summary>
    private static string MemberDisplayName(INamedTypeSymbol type, string key)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers())
            {
                if (member.IsStatic || member is not (IPropertySymbol or IFieldSymbol) || member.IsImplicitlyDeclared)
                    continue;
                var effective = (GetForgeMapName(member) ?? member.Name).ToLowerInvariant();
                if (effective == key)
                    return member.Name;
            }
        }
        return key;
    }

    private static bool IsForgeAttribute(AttributeData a, string fqn)
        => a.AttributeClass?.ToDisplayString() == fqn;

    private static AttributeData? GetForgeClassAttribute(INamedTypeSymbol type)
    {
        return type.GetAttributes()
            .FirstOrDefault(a => IsForgeAttribute(a, "FreakyKit.Forge.ForgeAttribute"));
    }

    private static AttributeData? GetForgeAttribute(IMethodSymbol method)
    {
        return method.GetAttributes()
            .FirstOrDefault(a => IsForgeAttribute(a, "FreakyKit.Forge.ForgeMethodAttribute"));
    }

    private static bool HasForgeAttribute(IMethodSymbol method)
    {
        return GetForgeAttribute(method) != null;
    }

    private static bool HasIgnoreAttribute(ISymbol member)
        => member.GetAttributes().Any(a =>
            IsForgeAttribute(a, "FreakyKit.Forge.ForgeIgnoreAttribute"));

    private static string? GetForgeMapName(ISymbol member) => ForgeMatching.GetForgeMapName(member);

    private static ForgeMode GetForgeMode(AttributeData attr)
    {
        var namedArg = attr.NamedArguments.FirstOrDefault(a => a.Key == "Mode");
        if (namedArg.Value.Value is int val)
            return (ForgeMode)val;
        return ForgeMode.Implicit;
    }

    private static bool GetIncludePrivateMethods(AttributeData attr)
    {
        var namedArg = attr.NamedArguments.FirstOrDefault(a => a.Key == "ShouldIncludePrivate");
        if (namedArg.Value.Value is bool val)
            return val;
        return false;
    }

    private static bool GetBoolProperty(AttributeData attr, string name)
    {
        var namedArg = attr.NamedArguments.FirstOrDefault(a => a.Key == name);
        if (namedArg.Value.Value is bool val)
            return val;
        return false;
    }

    // Local enum mirror to avoid referencing the core library from analyzers
    private enum ForgeMode
    {
        Implicit = 0,
        Explicit = 1
    }
}
