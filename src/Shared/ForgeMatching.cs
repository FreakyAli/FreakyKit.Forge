// Shared matching rules, compiled into BOTH the generator and the analyzer (linked source, see the
// <Compile Include="..\Shared\**\*.cs" /> items in their .csproj files). Anything that decides whether
// or how a member maps lives here, so the analyzer's diagnostics can't disagree with generated code.
// Keep it free of generator- or analyzer-specific types.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace FreakyKit.Forge.Shared;

internal static class ForgeMatching
{
    private static readonly SymbolDisplayFormat TypeIdentityFormat =
        SymbolDisplayFormat.CSharpErrorMessageFormat.RemoveMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    /// <summary>
    /// Display string used to decide whether two types are "the same" for matching. A nullable reference
    /// annotation (<c>Address?</c>) is not a different type, so it is dropped at every nesting level;
    /// <c>int?</c> (Nullable&lt;T&gt;) is a different type and is kept.
    /// </summary>
    public static string TypeIdentity(ITypeSymbol type) => type.ToDisplayString(TypeIdentityFormat);

    /// <summary>An identifier as C# source writes it: a reserved keyword gets an <c>@</c> (<c>@event</c>, <c>@class</c>).</summary>
    public static string EscapeIdentifier(string name)
        => SyntaxFacts.IsReservedKeyword(SyntaxFacts.GetKeywordKind(name)) ? "@" + name : name;

    /// <summary>The type's members followed by those of its base types (excluding <c>object</c>).</summary>
    public static IEnumerable<ISymbol> MembersIncludingInherited(INamedTypeSymbol type)
    {
        for (var current = type; current != null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
            foreach (var member in current.GetMembers())
                yield return member;
    }

    /// <summary>
    /// Whether generated code in the forge assembly (a static, non-derived context) can access the member:
    /// public, or internal to the forge assembly or to an assembly that grants it
    /// <c>[InternalsVisibleTo]</c>. A null <paramref name="forgeAssembly"/> treats internal as accessible.
    /// </summary>
    public static bool IsAccessibleFromForge(ISymbol member, IAssemblySymbol? forgeAssembly)
    {
        switch (member.DeclaredAccessibility)
        {
            case Accessibility.Public:
                return true;
            case Accessibility.Internal:
            case Accessibility.ProtectedOrInternal:
                return forgeAssembly == null
                    || SymbolEqualityComparer.Default.Equals(member.ContainingAssembly, forgeAssembly)
                    || (member.ContainingAssembly?.GivesAccessTo(forgeAssembly) ?? false);
            default:
                return false;
        }
    }

    /// <summary>The property has a getter the forge assembly can call.</summary>
    public static bool IsReadableFromForge(IPropertySymbol prop, IAssemblySymbol? forgeAssembly)
        => prop.GetMethod != null && IsAccessibleFromForge(prop.GetMethod, forgeAssembly);

    /// <summary>The <c>[ForgeMap("Name")]</c> name of the member, or null when it has none.</summary>
    public static string? GetForgeMapName(ISymbol member)
    {
        var attr = member.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeMapAttribute");
        if (attr != null && attr.ConstructorArguments.Length == 1 && attr.ConstructorArguments[0].Value is string name)
            return name;
        return null;
    }

    /// <summary>
    /// The instance property or field that generated code reaches through the lookup key
    /// (<c>[ForgeMap]</c> name or member name, lower-case), searching the type and its base types. The most
    /// derived accessible declaration wins: a derived <c>new</c> property hides the base one, and an
    /// inaccessible member doesn't hide anything.
    /// </summary>
    public static ISymbol? FindMemberByKey(INamedTypeSymbol type, string keyLower, IAssemblySymbol? forgeAssembly)
    {
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in MembersIncludingInherited(type))
        {
            if (member.IsStatic || member.IsImplicitlyDeclared) continue;
            if (member is IPropertySymbol { IsIndexer: true }) continue;
            if (member is not (IPropertySymbol or IFieldSymbol)) continue;
            if (!IsAccessibleFromForge(member, forgeAssembly)) continue;
            if (!seenNames.Add(member.Name)) continue;
            if ((GetForgeMapName(member) ?? member.Name).ToLowerInvariant() == keyLower)
                return member;
        }
        return null;
    }

    /// <summary>
    /// The destination member behind the key can't be assigned by generated code: no setter, a setter the
    /// forge assembly can't call (<c>private set</c>), or a readonly/const field. Init-only setters are
    /// not read-only here (object initializers can set them); see <see cref="IsInitOnlyMember"/>.
    /// </summary>
    public static bool IsReadOnlyMember(INamedTypeSymbol type, string keyLower, IAssemblySymbol? forgeAssembly)
        => FindMemberByKey(type, keyLower, forgeAssembly) switch
        {
            IPropertySymbol p => p.SetMethod == null || !IsAccessibleFromForge(p.SetMethod, forgeAssembly),
            IFieldSymbol f => f.IsReadOnly || f.IsConst,
            _ => false,
        };

    /// <summary>The destination member behind the key has an <c>init</c> setter.</summary>
    public static bool IsInitOnlyMember(INamedTypeSymbol type, string keyLower, IAssemblySymbol? forgeAssembly)
        => FindMemberByKey(type, keyLower, forgeAssembly) is IPropertySymbol { SetMethod.IsInitOnly: true };

    /// <summary>
    /// The user-written implementation part of a partial method declaration, or null. Implementations in
    /// generated files (<c>*.g.cs</c>, e.g. the generator's own output, which the analyzer sees in a real build)
    /// don't count. A declaration with one is never generated: FKF020 when it has <c>[ForgeMethod]</c>,
    /// otherwise FKF022 (implicit mode).
    /// </summary>
    public static IMethodSymbol? GetHandWrittenImplementation(IMethodSymbol definition)
    {
        var implementation = definition.PartialImplementationPart;
        if (implementation == null)
            return null;
        foreach (var syntaxRef in implementation.DeclaringSyntaxReferences)
        {
            var path = syntaxRef.SyntaxTree.FilePath;
            if (path != null && path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase))
                return null;
        }
        return implementation;
    }

    // ─── Method shape ─────────────────────────────────────────────────────────

    /// <summary>
    /// A forge method declaration: static, partial without a body, and a valid signature
    /// (<see cref="GetSignatureShapeViolation"/>).
    /// </summary>
    public static bool IsForgeMethodShape(IMethodSymbol method)
        => method.IsStatic && method.IsPartialDefinition && GetSignatureShapeViolation(method) == null;

    /// <summary>
    /// Why the method's signature isn't a forge method signature, phrased to complete
    /// "Method 'X' has [ForgeMethod] but ..."; null when it is one. Valid signatures:
    /// <list type="bullet">
    /// <item>Create: returns the destination, one parameter (the source).</item>
    /// <item>Update: returns void, two parameters (source, destination).</item>
    /// <item>Generic create: declares type parameters, returns the destination, takes the source and then any
    /// number of mapper parameters (<c>Func&lt;TIn, TOut&gt;</c>, see <see cref="GetMappers"/>), at most one per
    /// type pair.</item>
    /// <item>Generic update: declares type parameters, returns void, takes the source and the destination and then
    /// any number of mapper parameters.</item>
    /// </list>
    /// Doesn't check <c>static</c> / <c>partial</c>.
    /// </summary>
    public static string? GetSignatureShapeViolation(IMethodSymbol method)
    {
        if (method.TypeParameters.Length == 0)
        {
            if (method.ReturnsVoid && method.Parameters.Length != 2)
                return $"returns void and has {method.Parameters.Length} parameter(s) (update methods need exactly two: source and destination)";
            if (!method.ReturnsVoid && method.Parameters.Length != 1)
                return $"returns a value and has {method.Parameters.Length} parameter(s) (create methods need exactly one: the source)";
            return null;
        }

        if (method.ReturnsVoid && method.Parameters.Length < 2)
            return $"returns void and has {method.Parameters.Length} parameter(s) (generic update methods need the source and the destination, then any Func<TIn, TOut> mappers)";
        if (method.Parameters.Length == 0)
            return "returns a value and has no parameters (the first parameter of a forge method is the source)";

        var seen = new HashSet<string>();
        for (int i = FirstMapperIndex(method); i < method.Parameters.Length; i++)
        {
            var parameter = method.Parameters[i];
            if (!TryGetMapperTypes(parameter, out var from, out var to))
                return $"has parameter '{parameter.Name}' of type '{parameter.Type.ToDisplayString()}' after the " +
                       (method.ReturnsVoid ? "destination" : "source") +
                       " (the other parameters of a generic forge method must be Func<TIn, TOut> mappers)";
            if (!seen.Add(TypeIdentity(from!) + " -> " + TypeIdentity(to!)))
                return $"has more than one mapper from '{from!.ToDisplayString()}' to '{to!.ToDisplayString()}'";
        }
        return null;
    }

    /// <summary>
    /// The mapper parameters of a generic forge method: every parameter after the source (create) or the
    /// destination (update), each a
    /// <c>Func&lt;TIn, TOut&gt;</c> that maps one type to another. Members, collection elements, dictionary values
    /// and constructor parameters whose types only a mapper maps are mapped by calling it. Empty for a
    /// non-generic method.
    /// </summary>
    public static IReadOnlyList<TypeMapper> GetMappers(IMethodSymbol method)
    {
        if (method.TypeParameters.Length == 0 || method.Parameters.Length <= FirstMapperIndex(method))
            return Array.Empty<TypeMapper>();
        var mappers = new List<TypeMapper>();
        for (int i = FirstMapperIndex(method); i < method.Parameters.Length; i++)
        {
            if (TryGetMapperTypes(method.Parameters[i], out var from, out var to))
                mappers.Add(new TypeMapper(method.Parameters[i], from!, to!));
        }
        return mappers;
    }

    /// <summary>Index of a generic forge method's first mapper parameter: after the source, or after the destination of an update method.</summary>
    public static int FirstMapperIndex(IMethodSymbol method) => method.ReturnsVoid ? 2 : 1;

    /// <summary>A forge method with the update shape (void; source, destination, and for a generic method mappers).</summary>
    public static bool IsUpdateShape(IMethodSymbol method)
        => method.ReturnsVoid && method.Parameters.Length >= 2 && GetSignatureShapeViolation(method) == null;

    private static bool TryGetMapperTypes(IParameterSymbol parameter, out ITypeSymbol? from, out ITypeSymbol? to)
    {
        from = to = null;
        if (parameter.RefKind != RefKind.None || parameter.IsParams)
            return false;
        if (parameter.Type is not INamedTypeSymbol { Arity: 2 } func ||
            func.OriginalDefinition.ToDisplayString() != "System.Func<T, TResult>")
            return false;
        from = func.TypeArguments[0];
        to = func.TypeArguments[1];
        return true;
    }

    /// <summary>The mapper that maps <paramref name="sourceType"/> to <paramref name="destType"/> (types compared by <see cref="TypeIdentity"/>), or null.</summary>
    public static TypeMapper? FindMapper(IReadOnlyList<TypeMapper>? mappers, ITypeSymbol sourceType, ITypeSymbol destType)
    {
        if (mappers == null || mappers.Count == 0)
            return null;
        var src = TypeIdentity(sourceType);
        var dest = TypeIdentity(destType);
        foreach (var mapper in mappers)
        {
            if (TypeIdentity(mapper.From) == src && TypeIdentity(mapper.To) == dest)
                return mapper;
        }
        return null;
    }

    /// <summary>True when <c>[ForgeIgnore]</c> on the member applies on the given side (Side: Both=0, Source=1, Destination=2).</summary>
    public static bool IsIgnored(ISymbol member, bool isSourceSide)
    {
        var attr = member.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeIgnoreAttribute");
        if (attr == null) return false;

        var sideArg = attr.NamedArguments.FirstOrDefault(a => a.Key == "Side");
        int side = sideArg.Key != null && sideArg.Value.Value is int sv ? sv : 0;
        return side == 0 || (side == 1 && isSourceSide) || (side == 2 && !isSourceSide);
    }

    // ─── Member collection ────────────────────────────────────────────────────

    /// <summary>
    /// Builds the lookup-key → member map for one side of a mapping, and records why every member that
    /// could have taken part was left out. The generator turns the result into code and its own
    /// diagnostics (FKF105, FKF400, FKF113); the analyzer turns it into its diagnostics (FKF102, FKF103,
    /// FKF108, FKF109, FKF112). Both read the same decisions, so they can't disagree.
    /// <list type="bullet">
    /// <item>Walks the type, then its base types. The first member to claim a key wins, so a derived
    /// member hides a base member with the same key; later claimants are <see cref="MemberSkipReason.DuplicateKey"/>.</item>
    /// <item>Static members and indexers are not considered.</item>
    /// <item>A member generated code can't reach is <see cref="MemberSkipReason.Inaccessible"/> — recorded only
    /// for properties and (when included) fields that aren't <c>[ForgeIgnore]</c>d, since only those could
    /// have mapped (FKF113).</item>
    /// <item><c>[ForgeIgnore]</c> is checked before getter readability, so an ignored write-only member is
    /// <see cref="MemberSkipReason.Ignored"/>, not <see cref="MemberSkipReason.NoReadableGetter"/>.</item>
    /// <item>A destination property whose setter generated code can't call (<c>private set</c>) is still collected:
    /// <see cref="DecideMember"/> classifies it <see cref="MemberDecisionKind.ReadOnly"/>, so it claims its key and
    /// both the generator (skip) and the analyzer (FKF107) see it.</item>
    /// </list>
    /// </summary>
    public static MemberCollection CollectMembers(
        INamedTypeSymbol type,
        bool includeFields,
        bool isSourceSide,
        IAssemblySymbol? forgeAssembly)
    {
        var members = new Dictionary<string, CollectedMember>();
        var skipped = new List<SkippedMember>();

        for (var currentType = type; currentType != null; currentType = currentType.BaseType)
        {
            bool isDeclared = SymbolEqualityComparer.Default.Equals(currentType, type);

            foreach (var member in currentType.GetMembers())
            {
                if (member.IsStatic) continue;

                bool isField;
                ITypeSymbol memberType;
                if (member is IPropertySymbol prop)
                {
                    if (prop.IsIndexer) continue;
                    isField = false;
                    memberType = prop.Type;
                }
                else if (member is IFieldSymbol field)
                {
                    isField = true;
                    memberType = field.Type;
                }
                else
                {
                    continue;
                }

                var mapName = GetForgeMapName(member);
                var key = (mapName ?? member.Name).ToLowerInvariant();

                if (!IsAccessibleFromForge(member, forgeAssembly))
                {
                    if (!member.IsImplicitlyDeclared && (!isField || includeFields) && !IsIgnored(member, isSourceSide))
                        skipped.Add(new SkippedMember(member, key, mapName, MemberSkipReason.Inaccessible, isDeclared));
                    continue;
                }

                if (IsIgnored(member, isSourceSide))
                {
                    skipped.Add(new SkippedMember(member, key, mapName, MemberSkipReason.Ignored, isDeclared));
                    continue;
                }

                if (member is IPropertySymbol p)
                {
                    if (isSourceSide && !IsReadableFromForge(p, forgeAssembly))
                    {
                        skipped.Add(new SkippedMember(member, key, mapName, MemberSkipReason.NoReadableGetter, isDeclared));
                        continue;
                    }
                }
                else if (!includeFields)
                {
                    skipped.Add(new SkippedMember(member, key, mapName, MemberSkipReason.FieldsExcluded, isDeclared));
                    continue;
                }

                if (members.ContainsKey(key))
                {
                    skipped.Add(new SkippedMember(member, key, mapName, MemberSkipReason.DuplicateKey, isDeclared));
                    continue;
                }

                members[key] = new CollectedMember(member, key, memberType, isField, mapName, isDeclared);
            }
        }

        return new MemberCollection(members, skipped);
    }

    // ─── [ForgeMethod] options ────────────────────────────────────────────────

    /// <summary>The matching options a forge method declares through <c>[ForgeMethod]</c> (all default to false).</summary>
    public static MatchOptions ReadMatchOptions(IMethodSymbol method)
    {
        var attr = method.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgeMethodAttribute");
        bool Flag(string name) => attr != null &&
            attr.NamedArguments.Any(a => a.Key == name && a.Value.Value is true);
        bool isUpdate = method.ReturnsVoid && method.Parameters.Length >= 2;
        return new MatchOptions(
            includeFields: Flag("ShouldIncludeFields"),
            allowNested: Flag("AllowNestedForging"),
            allowFlattening: Flag("AllowFlattening"),
            isUpdate: isUpdate);
    }

    // ─── Collection shapes ────────────────────────────────────────────────────

    /// <summary>
    /// Element type of an array, a generic collection from System.Collections.Generic / .Immutable /
    /// .ObjectModel, or any type implementing <c>IEnumerable&lt;T&gt;</c>; null otherwise.
    /// </summary>
    public static ITypeSymbol? GetCollectionElementType(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol arrayType)
            return arrayType.ElementType;

        if (type is INamedTypeSymbol named && named.IsGenericType && named.TypeArguments.Length == 1)
        {
            var def = named.OriginalDefinition.ToDisplayString();
            if (def.StartsWith("System.Collections.Generic.") ||
                def.StartsWith("System.Collections.Immutable.") ||
                def.StartsWith("System.Collections.ObjectModel."))
                return named.TypeArguments[0];
        }

        if (type is INamedTypeSymbol namedType)
        {
            foreach (var iface in namedType.AllInterfaces)
            {
                if (iface.IsGenericType && iface.TypeArguments.Length == 1 &&
                    iface.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.IEnumerable<T>")
                    return iface.TypeArguments[0];
            }
        }
        return null;
    }

    /// <summary>Key and value types of <c>Dictionary</c>, <c>IDictionary</c> or <c>IReadOnlyDictionary</c>.</summary>
    public static bool GetDictionaryKeyValueTypes(ITypeSymbol type, out ITypeSymbol? keyType, out ITypeSymbol? valueType)
    {
        keyType = null;
        valueType = null;
        if (type is INamedTypeSymbol named && named.IsGenericType && named.TypeArguments.Length == 2)
        {
            var def = named.OriginalDefinition.ToDisplayString();
            if (def == "System.Collections.Generic.Dictionary<TKey, TValue>" ||
                def == "System.Collections.Generic.IDictionary<TKey, TValue>" ||
                def == "System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>")
            {
                keyType = named.TypeArguments[0];
                valueType = named.TypeArguments[1];
                return true;
            }
        }
        return false;
    }

    // ─── Pair classification ──────────────────────────────────────────────────

    /// <summary>
    /// How a source member of type <paramref name="sourceType"/> maps to a destination member of type
    /// <paramref name="destType"/> with the same key. The first rule that applies wins:
    /// <list type="number">
    /// <item>Same type (nullable reference annotations ignored, <see cref="TypeIdentity"/>).</item>
    /// <item><c>T?</c> → <c>T</c> (unwrap) or <c>T</c> → <c>T?</c>.</item>
    /// <item>A mapper parameter of a generic forge method (<paramref name="mappers"/>) for the whole type.</item>
    /// <item>Enum → enum; enum ↔ string.</item>
    /// <item>Dictionary → dictionary with the same key type, then collection → collection, when the values /
    /// elements map (see <see cref="ResolveElement"/>).</item>
    /// <item>A <c>[ForgeConverter]</c> for the whole type (<see cref="FindConverter"/>), then an implicit conversion.</item>
    /// <item>A nested forge method for the whole type (<see cref="FindNestedForge"/>): <see cref="PairStrategy.Nested"/>,
    /// or <see cref="PairStrategy.NestedDisabled"/> without <c>AllowNestedForging</c>.</item>
    /// <item>A dictionary value / collection element that only a nested forge method could map, with nested forging
    /// disabled: <see cref="PairStrategy.NestedDisabled"/> (<see cref="PairDecision.ViaElement"/>).</item>
    /// <item>Otherwise <see cref="PairStrategy.Incompatible"/>.</item>
    /// </list>
    /// </summary>
    public static PairDecision ClassifyPair(
        ITypeSymbol sourceType,
        ITypeSymbol destType,
        INamedTypeSymbol forgeClass,
        IReadOnlyList<INamedTypeSymbol> usedClasses,
        bool allowNested,
        Compilation compilation,
        IReadOnlyList<TypeMapper>? mappers = null)
    {
        if (TypeIdentity(sourceType) == TypeIdentity(destType))
            return new PairDecision(PairStrategy.SameType);

        if (NullableUnderlying(sourceType) is ITypeSymbol srcInner && TypeIdentity(srcInner) == TypeIdentity(destType))
            return new PairDecision(PairStrategy.Nullable, nullableUnwrap: true);
        if (NullableUnderlying(destType) is ITypeSymbol destInner && TypeIdentity(destInner) == TypeIdentity(sourceType))
            return new PairDecision(PairStrategy.Nullable);

        var mapper = FindMapper(mappers, sourceType, destType);
        if (mapper != null)
            return new PairDecision(PairStrategy.Mapper, mapper: mapper);

        bool srcEnum = sourceType.TypeKind == TypeKind.Enum;
        bool destEnum = destType.TypeKind == TypeKind.Enum;
        if (srcEnum && destEnum)
            return new PairDecision(PairStrategy.Enum);
        bool srcString = sourceType.SpecialType == SpecialType.System_String;
        bool destString = destType.SpecialType == SpecialType.System_String;
        if ((srcEnum && destString) || (srcString && destEnum))
            return new PairDecision(PairStrategy.EnumString);

        ForgeMethodMatch? disabledElementMethod = null;

        if (GetDictionaryKeyValueTypes(sourceType, out var srcKey, out var srcVal) &&
            GetDictionaryKeyValueTypes(destType, out var destKey, out var destVal) &&
            TypeIdentity(srcKey!) == TypeIdentity(destKey!))
        {
            var value = ResolveElement(srcVal!, destVal!, forgeClass, usedClasses, allowNested, out var disabled, mappers);
            if (value != null)
                return new PairDecision(PairStrategy.Dictionary, element: value, sourceElement: srcVal, destElement: destVal);
            disabledElementMethod ??= disabled;
        }

        var srcElem = GetCollectionElementType(sourceType);
        var destElem = GetCollectionElementType(destType);
        if (srcElem != null && destElem != null)
        {
            var element = ResolveElement(srcElem, destElem, forgeClass, usedClasses, allowNested, out var disabled, mappers);
            if (element != null)
                return new PairDecision(PairStrategy.Collection, element: element, sourceElement: srcElem, destElement: destElem);
            disabledElementMethod ??= disabled;
        }

        var converter = FindConverter(forgeClass, sourceType, destType, usedClasses);
        if (converter != null)
            return new PairDecision(PairStrategy.Converter, method: converter);

        if (compilation.ClassifyCommonConversion(sourceType, destType).IsImplicit)
            return new PairDecision(PairStrategy.ImplicitConversion, isLossy: IsLossyConversion(sourceType, destType));

        var nested = FindNestedForge(forgeClass, sourceType, destType, usedClasses);
        if (nested != null)
            return new PairDecision(allowNested ? PairStrategy.Nested : PairStrategy.NestedDisabled, method: nested);

        if (disabledElementMethod != null)
            return new PairDecision(PairStrategy.NestedDisabled, method: disabledElementMethod, viaElement: true);

        return new PairDecision(PairStrategy.Incompatible);
    }

    /// <summary>
    /// How a collection element (or dictionary value) maps: the same type, a mapper parameter of a generic forge
    /// method (<paramref name="mappers"/>), a nested forge method (with <paramref name="allowNested"/>), or a converter. Null when none applies; then
    /// <paramref name="disabledNested"/> is the nested forge method that would have mapped it if nested forging
    /// were enabled, if any.
    /// </summary>
    public static ElementMapping? ResolveElement(
        ITypeSymbol sourceElement,
        ITypeSymbol destElement,
        INamedTypeSymbol forgeClass,
        IReadOnlyList<INamedTypeSymbol> usedClasses,
        bool allowNested,
        out ForgeMethodMatch? disabledNested,
        IReadOnlyList<TypeMapper>? mappers = null)
    {
        disabledNested = null;
        if (TypeIdentity(sourceElement) == TypeIdentity(destElement))
            return new ElementMapping(ElementStrategy.Same, null);

        var mapper = FindMapper(mappers, sourceElement, destElement);
        if (mapper != null)
            return new ElementMapping(ElementStrategy.Mapper, null, mapper);

        var nested = FindNestedForge(forgeClass, sourceElement, destElement, usedClasses);
        if (allowNested && nested != null)
            return new ElementMapping(ElementStrategy.Nested, nested);

        var converter = FindConverter(forgeClass, sourceElement, destElement, usedClasses);
        if (converter != null)
            return new ElementMapping(ElementStrategy.Converter, converter);

        disabledNested = nested;
        return null;
    }

    /// <summary>Implicit numeric conversions that can lose precision (FKF203).</summary>
    public static bool IsLossyConversion(ITypeSymbol sourceType, ITypeSymbol destType)
    {
        var src = sourceType.SpecialType;
        var dest = destType.SpecialType;
        if (src == SpecialType.System_Single && dest == SpecialType.System_Double)
            return true;
        if ((src == SpecialType.System_Int32 || src == SpecialType.System_UInt32) && dest == SpecialType.System_Single)
            return true;
        if ((src == SpecialType.System_Int64 || src == SpecialType.System_UInt64) &&
            (dest == SpecialType.System_Single || dest == SpecialType.System_Double))
            return true;
        return false;
    }

    // ─── Member decision ──────────────────────────────────────────────────────

    /// <summary>
    /// What happens to one destination member of a create/update method. The generator turns the decision into
    /// an assignment (or a skip); the analyzer turns it into FKF100/FKF101/FKF107/FKF110/FKF111/FKF202/FKF300.
    /// In order:
    /// <list type="number">
    /// <item>Set through the selected constructor (<paramref name="constructorBoundKeys"/>) → <see cref="MemberDecisionKind.ConstructorBound"/>.</item>
    /// <item>Can't be assigned (<see cref="IsReadOnlyMember"/>) → <see cref="MemberDecisionKind.ReadOnly"/>; <c>init</c>-only in an
    /// update method → <see cref="MemberDecisionKind.InitOnlyInUpdate"/>.</item>
    /// <item>No source member with its key: flattened (<see cref="ResolveFlattening"/>, with <c>AllowFlattening</c>) or
    /// <see cref="MemberDecisionKind.Unmatched"/>.</item>
    /// <item>Otherwise <see cref="MemberDecisionKind.Matched"/>, with the pair classified by <see cref="ClassifyPair"/>.</item>
    /// </list>
    /// </summary>
    public static MemberDecision DecideMember(
        CollectedMember destination,
        INamedTypeSymbol sourceType,
        INamedTypeSymbol destType,
        IReadOnlyDictionary<string, CollectedMember> sourceMembers,
        ICollection<string> constructorBoundKeys,
        MatchOptions options,
        INamedTypeSymbol forgeClass,
        IReadOnlyList<INamedTypeSymbol> usedClasses,
        Compilation compilation,
        string sourceParamName,
        IReadOnlyList<TypeMapper>? mappers = null)
    {
        var key = destination.Key;
        var forgeAssembly = forgeClass.ContainingAssembly;
        sourceMembers.TryGetValue(key, out var source);

        // A constructor parameter sets the member with its name, even when [ForgeMap] gives the member another key
        if (constructorBoundKeys.Contains(key) || constructorBoundKeys.Contains(destination.Name.ToLowerInvariant()))
            return new MemberDecision(MemberDecisionKind.ConstructorBound, destination, source);
        if (IsReadOnlyMember(destType, key, forgeAssembly))
            return new MemberDecision(MemberDecisionKind.ReadOnly, destination, source);
        bool initOnly = IsInitOnlyMember(destType, key, forgeAssembly);
        if (initOnly && options.IsUpdate)
            return new MemberDecision(MemberDecisionKind.InitOnlyInUpdate, destination, source, isInitOnly: true);

        if (source == null)
        {
            if (!options.AllowFlattening)
                return new MemberDecision(MemberDecisionKind.Unmatched, destination, null, isInitOnly: initOnly);
            var flattening = ResolveFlattening(sourceType, key, destination.Type, sourceParamName, forgeAssembly);
            return new MemberDecision(
                flattening.Resolved ? MemberDecisionKind.Flattened : MemberDecisionKind.Unmatched,
                destination, null, flattening: flattening, isInitOnly: initOnly);
        }

        var pair = ClassifyPair(source.Type, destination.Type, forgeClass, usedClasses, options.AllowNested, compilation, mappers);
        return new MemberDecision(MemberDecisionKind.Matched, destination, source, pair: pair, isInitOnly: initOnly);
    }

    // ─── [ForgeIncludes] profiles ─────────────────────────────────────────────

    /// <summary>The <c>[ForgeIncludes]</c> classes of a forge class, in declaration order (same filter as <see cref="GetForgeUsesClasses"/>).</summary>
    public static IReadOnlyList<INamedTypeSymbol> GetForgeIncludesClasses(INamedTypeSymbol forgeClass)
        => GetReferencedForgeClasses(forgeClass, "FreakyKit.Forge.ForgeIncludesAttribute");

    /// <summary>
    /// The profile methods whose assignments a create/update method from <paramref name="sourceType"/> to
    /// <paramref name="destType"/> inherits, in order: forge-shaped static partial methods of each profile class
    /// (not polymorphic dispatch, not collection or dictionary projections, not implemented by hand) whose source and destination types
    /// the consuming ones convert to implicitly. A generic profile method is returned constructed: its type arguments are
    /// inferred from the consuming source and destination types (<see cref="TryConstructProfileMethod"/>).
    /// </summary>
    public static IReadOnlyList<(INamedTypeSymbol ProfileClass, IMethodSymbol Method)> FindCompatibleProfileMethods(
        ITypeSymbol sourceType,
        ITypeSymbol destType,
        IReadOnlyList<INamedTypeSymbol> profileClasses,
        Compilation compilation)
    {
        var result = new List<(INamedTypeSymbol, IMethodSymbol)>();
        foreach (var profile in profileClasses)
        {
            foreach (var m in profile.GetMembers().OfType<IMethodSymbol>())
            {
                if (!IsForgeMethodShape(m)) continue;
                bool isUpdate = IsUpdateShape(m);
                if (m.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "FreakyKit.Forge.ForgePolymorphicAttribute"))
                    continue;
                // Implemented by hand: not generated, so there are no generated assignments to inherit
                if (GetHandWrittenImplementation(m) != null)
                    continue;

                var method = m;
                if (m.TypeParameters.Length != 0)
                {
                    var constructed = TryConstructProfileMethod(m, sourceType, destType, isUpdate, compilation);
                    if (constructed == null) continue;
                    method = constructed;
                }

                var profileSrc = method.Parameters[0].Type;
                var profileDest = isUpdate ? method.Parameters[1].Type : method.ReturnType;
                if (GetCollectionElementType(profileSrc) != null && GetCollectionElementType(profileDest) != null) continue;
                if (GetDictionaryKeyValueTypes(profileSrc, out _, out _) || GetDictionaryKeyValueTypes(profileDest, out _, out _)) continue;

                var srcConversion = compilation.ClassifyCommonConversion(sourceType, profileSrc);
                var destConversion = compilation.ClassifyCommonConversion(destType, profileDest);
                if ((srcConversion.IsIdentity || srcConversion.IsImplicit) && (destConversion.IsIdentity || destConversion.IsImplicit))
                    result.Add((profile, method));
            }
        }
        return result;
    }

    /// <summary>
    /// A generic profile method constructed for a consuming method from <paramref name="sourceType"/> to
    /// <paramref name="destType"/>, or null when it doesn't apply. Each type parameter is inferred by matching the
    /// profile's source and destination types against the consuming ones, or a base type or interface of them with
    /// the same generic definition (<c>Envelope&lt;T&gt;</c> against <c>Envelope&lt;int&gt;</c> or a class deriving from it).
    /// Null when a type parameter isn't inferred, is inferred two different ways, or breaks its constraints
    /// (checked with <paramref name="compilation"/>'s conversions when given, see <see cref="SatisfiesConstraints"/>).
    /// </summary>
    public static IMethodSymbol? TryConstructProfileMethod(
        IMethodSymbol profileMethod, ITypeSymbol sourceType, ITypeSymbol destType, bool isUpdate, Compilation? compilation = null)
    {
        var inferred = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
        var profileDest = isUpdate ? profileMethod.Parameters[1].Type : profileMethod.ReturnType;
        if (!InferTypeArguments(profileMethod.Parameters[0].Type, sourceType, profileMethod, inferred, exact: false) ||
            !InferTypeArguments(profileDest, destType, profileMethod, inferred, exact: false))
            return null;

        return ConstructIfSatisfied(profileMethod, inferred, compilation);
    }

    /// <summary>
    /// A generic method constructed so its parameters are exactly <paramref name="parameterTypes"/> (type arguments
    /// inferred by matching each parameter type against the given one), or null when they don't fit, a type
    /// parameter isn't inferred, or a constraint is broken. Used for generic before/after hooks of generic forge
    /// methods, whose type parameters may be named differently. Constraints are checked with
    /// <paramref name="compilation"/>'s conversions when given (see <see cref="SatisfiesConstraints"/>).
    /// </summary>
    public static IMethodSymbol? TryConstructForParameters(
        IMethodSymbol method, IReadOnlyList<ITypeSymbol> parameterTypes, Compilation? compilation = null)
    {
        if (!method.IsGenericMethod || method.Parameters.Length != parameterTypes.Count)
            return null;
        var inferred = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
        for (int i = 0; i < parameterTypes.Count; i++)
        {
            if (!InferTypeArguments(method.Parameters[i].Type, parameterTypes[i], method, inferred, exact: true))
                return null;
        }
        return ConstructIfSatisfied(method, inferred, compilation);
    }

    private static IMethodSymbol? ConstructIfSatisfied(
        IMethodSymbol method, Dictionary<ITypeParameterSymbol, ITypeSymbol> inferred, Compilation? compilation = null)
    {
        // Every type argument first: a constraint can mention other type parameters (where TOut : TIn)
        var arguments = new ITypeSymbol[method.TypeParameters.Length];
        for (int i = 0; i < arguments.Length; i++)
        {
            if (!inferred.TryGetValue(method.TypeParameters[i], out var argument))
                return null;
            arguments[i] = argument;
        }
        for (int i = 0; i < arguments.Length; i++)
        {
            if (!SatisfiesConstraints(method.TypeParameters[i], arguments[i], method, inferred, compilation))
                return null;
        }
        return method.Construct(arguments);
    }

    private static bool InferTypeArguments(
        ITypeSymbol pattern, ITypeSymbol actual, IMethodSymbol method,
        Dictionary<ITypeParameterSymbol, ITypeSymbol> inferred, bool exact)
    {
        if (pattern is ITypeParameterSymbol typeParameter &&
            SymbolEqualityComparer.Default.Equals(typeParameter.DeclaringMethod?.OriginalDefinition, method.OriginalDefinition))
        {
            if (inferred.TryGetValue(typeParameter, out var existing))
                return TypeIdentity(existing) == TypeIdentity(actual);
            inferred[typeParameter] = actual;
            return true;
        }

        // Nothing to infer: whether the types fit is the caller's conversion check (top level) or identity (nested)
        if (!ContainsMethodTypeParameter(pattern, method))
            return !exact || TypeIdentity(pattern) == TypeIdentity(actual);

        if (pattern is IArrayTypeSymbol patternArray)
            return actual is IArrayTypeSymbol actualArray && actualArray.Rank == patternArray.Rank &&
                   InferTypeArguments(patternArray.ElementType, actualArray.ElementType, method, inferred, exact: true);

        if (pattern is not INamedTypeSymbol patternNamed)
            return false;

        foreach (var candidate in exact ? new[] { actual } : SelfBaseTypesAndInterfaces(actual))
        {
            if (candidate is not INamedTypeSymbol candidateNamed ||
                !SymbolEqualityComparer.Default.Equals(candidateNamed.OriginalDefinition, patternNamed.OriginalDefinition))
                continue;
            var trial = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(inferred, SymbolEqualityComparer.Default);
            var matched = true;
            for (int i = 0; i < patternNamed.TypeArguments.Length && matched; i++)
                matched = InferTypeArguments(patternNamed.TypeArguments[i], candidateNamed.TypeArguments[i], method, trial, exact: true);
            if (!matched) continue;
            foreach (var kvp in trial)
                inferred[kvp.Key] = kvp.Value;
            return true;
        }
        return false;
    }

    private static IEnumerable<ITypeSymbol> SelfBaseTypesAndInterfaces(ITypeSymbol type)
    {
        for (var t = type; t != null; t = t.BaseType)
            yield return t;
        foreach (var i in type.AllInterfaces)
            yield return i;
    }

    private static bool ContainsMethodTypeParameter(ITypeSymbol type, IMethodSymbol method)
    {
        switch (type)
        {
            case ITypeParameterSymbol tp:
                return SymbolEqualityComparer.Default.Equals(tp.DeclaringMethod?.OriginalDefinition, method.OriginalDefinition);
            case IArrayTypeSymbol array:
                return ContainsMethodTypeParameter(array.ElementType, method);
            case INamedTypeSymbol named:
                return named.TypeArguments.Any(a => ContainsMethodTypeParameter(a, method));
            default:
                return false;
        }
    }

    private static bool SatisfiesConstraints(
        ITypeParameterSymbol typeParameter, ITypeSymbol argument, IMethodSymbol method,
        Dictionary<ITypeParameterSymbol, ITypeSymbol> inferred, Compilation? compilation)
    {
        bool isNullableValueType = argument.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
        if (typeParameter.HasReferenceTypeConstraint && !argument.IsReferenceType) return false;
        if (typeParameter.HasValueTypeConstraint && (!argument.IsValueType || isNullableValueType)) return false;
        if (typeParameter.HasUnmanagedTypeConstraint && !argument.IsUnmanagedType) return false;
        if (typeParameter.HasConstructorConstraint && !argument.IsValueType)
        {
            if (argument is ITypeParameterSymbol argumentParameter)
            {
                if (!argumentParameter.HasConstructorConstraint && !argumentParameter.HasValueTypeConstraint) return false;
            }
            else if (argument is not INamedTypeSymbol { IsAbstract: false } named ||
                     !named.InstanceConstructors.Any(c => c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public))
                return false;
        }
        // Each constraint type, with the inferred type arguments in place of the method's type parameters
        // (where T : IComparable<T>, where TOut : TIn), must be one the argument converts to by an identity,
        // implicit reference or boxing conversion (C# constraint satisfaction: variance included, so List<string>
        // satisfies IEnumerable<object>; never a user-defined conversion). A nullable value type satisfies no
        // interface constraint. Without a compilation, or for a constraint that can't be substituted, the constraint
        // must be the argument itself, one of its base types or interfaces, or, for a type parameter argument,
        // reachable through its own constraint types.
        var csharp = compilation as CSharpCompilation;
        List<ITypeSymbol>? targets = null;
        foreach (var constraint in typeParameter.ConstraintTypes)
        {
            if (csharp != null && SubstituteMethodTypeParameters(constraint, method, inferred, csharp) is ITypeSymbol substituted)
            {
                var conversion = csharp.ClassifyConversion(argument, substituted);
                bool satisfied = conversion.Exists && !conversion.IsUserDefined &&
                                 (conversion.IsIdentity || (conversion.IsImplicit && (conversion.IsReference || conversion.IsBoxing)));
                if (!satisfied || (isNullableValueType && conversion.IsBoxing))
                    return false;
                continue;
            }
            targets ??= ConversionTargets(argument).ToList();
            if (!targets.Any(t => MatchesConstraint(constraint, t, method, inferred)))
                return false;
        }
        return true;
    }

    /// <summary>
    /// <paramref name="type"/> with the method's type parameters replaced by their inferred arguments, or null when
    /// one isn't inferred or the type can't be rebuilt (a generic type nested in a type that uses them).
    /// </summary>
    private static ITypeSymbol? SubstituteMethodTypeParameters(
        ITypeSymbol type, IMethodSymbol method, Dictionary<ITypeParameterSymbol, ITypeSymbol> inferred, Compilation compilation)
    {
        if (!ContainsMethodTypeParameter(type, method))
            return type;
        switch (type)
        {
            case ITypeParameterSymbol typeParameter:
                return inferred.TryGetValue(typeParameter, out var argument) ? argument : null;
            case IArrayTypeSymbol array:
                return SubstituteMethodTypeParameters(array.ElementType, method, inferred, compilation) is ITypeSymbol element
                    ? compilation.CreateArrayTypeSymbol(element, array.Rank)
                    : null;
            case INamedTypeSymbol named when named.ContainingType == null || !ContainsMethodTypeParameter(named.ContainingType, method):
                var arguments = new ITypeSymbol[named.TypeArguments.Length];
                for (int i = 0; i < arguments.Length; i++)
                {
                    if (SubstituteMethodTypeParameters(named.TypeArguments[i], method, inferred, compilation) is not ITypeSymbol substituted)
                        return null;
                    arguments[i] = substituted;
                }
                return named.ConstructedFrom.Construct(arguments);
            default:
                return null;
        }
    }

    /// <summary>The type, its base types and interfaces, and for a type parameter the same for each of its constraint types.</summary>
    private static IEnumerable<ITypeSymbol> ConversionTargets(ITypeSymbol type)
    {
        foreach (var t in SelfBaseTypesAndInterfaces(type))
            yield return t;
        if (type is ITypeParameterSymbol typeParameter)
        {
            // C# rejects circular constraints, so this terminates
            foreach (var constraint in typeParameter.ConstraintTypes)
            {
                foreach (var t in ConversionTargets(constraint))
                    yield return t;
            }
        }
    }

    /// <summary>
    /// <paramref name="actual"/> is <paramref name="constraint"/> once the method's type parameters in it are replaced by
    /// their inferred arguments (types compared by <see cref="TypeIdentity"/>).
    /// </summary>
    private static bool MatchesConstraint(
        ITypeSymbol constraint, ITypeSymbol actual, IMethodSymbol method,
        Dictionary<ITypeParameterSymbol, ITypeSymbol> inferred)
    {
        if (constraint is ITypeParameterSymbol typeParameter &&
            SymbolEqualityComparer.Default.Equals(typeParameter.DeclaringMethod?.OriginalDefinition, method.OriginalDefinition))
            return inferred.TryGetValue(typeParameter, out var argument) && TypeIdentity(argument) == TypeIdentity(actual);

        if (!ContainsMethodTypeParameter(constraint, method))
            return TypeIdentity(constraint) == TypeIdentity(actual);

        if (constraint is IArrayTypeSymbol constraintArray)
            return actual is IArrayTypeSymbol actualArray && actualArray.Rank == constraintArray.Rank &&
                   MatchesConstraint(constraintArray.ElementType, actualArray.ElementType, method, inferred);

        if (constraint is INamedTypeSymbol constraintNamed && actual is INamedTypeSymbol actualNamed &&
            SymbolEqualityComparer.Default.Equals(constraintNamed.OriginalDefinition, actualNamed.OriginalDefinition))
        {
            for (int i = 0; i < constraintNamed.TypeArguments.Length; i++)
            {
                if (!MatchesConstraint(constraintNamed.TypeArguments[i], actualNamed.TypeArguments[i], method, inferred))
                    return false;
            }
            return true;
        }
        return false;
    }

    /// <summary>
    /// The consuming method's mapper an inherited assignment calls in place of the profile method's
    /// <paramref name="profileMapper"/>: the one with the same source and destination types, or null (FKF547).
    /// </summary>
    public static TypeMapper? FindConsumingMapper(TypeMapper profileMapper, IReadOnlyList<TypeMapper> consumingMappers)
        => FindMapper(consumingMappers, profileMapper.From, profileMapper.To);

    /// <summary>The mappers a member decision calls: the member's own, or its collection element's / dictionary value's.</summary>
    public static IEnumerable<TypeMapper> MappersUsedBy(MemberDecision decision)
    {
        if (decision.Pair?.Mapper != null)
            yield return decision.Pair.Mapper;
        if (decision.Pair?.Element?.Mapper != null)
            yield return decision.Pair.Element.Mapper;
    }

    /// <summary>
    /// The destination members <c>[ForgeIncludes]</c> profiles assign for a create/update method from
    /// <paramref name="sourceType"/> to <paramref name="destType"/>, and the source members those assignments read.
    /// Same rules as the generator's merge: each compatible profile method (<see cref="FindCompatibleProfileMethods"/>)
    /// decides its members with its own options and <c>[ForgeUses]</c> classes (<see cref="DecideMember"/>); members
    /// the consuming constructor sets (<paramref name="constructorBoundKeys"/>), <c>init</c>-only members in an update
    /// names the consuming destination doesn't have, and members calling a profile mapper the consuming method has no
    /// mapper for (<paramref name="consumingMappers"/>, FKF547) are not inherited. Members the consuming method maps
    /// itself still win (FKF537); callers only consult this for members it can't map.
    /// </summary>
    public static ProfileAssignments CollectProfileAssignments(
        IReadOnlyList<INamedTypeSymbol> profileClasses,
        INamedTypeSymbol sourceType,
        INamedTypeSymbol destType,
        ICollection<string> constructorBoundKeys,
        bool isUpdate,
        Compilation compilation,
        IReadOnlyList<TypeMapper>? consumingMappers = null)
    {
        var result = new ProfileAssignments();
        if (profileClasses.Count == 0)
            return result;

        var consumingDestNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var t = destType; t != null; t = t.BaseType)
        {
            foreach (var member in t.GetMembers())
            {
                if (member.IsStatic) continue;
                if (member is IPropertySymbol { IsIndexer: false } || member is IFieldSymbol { IsImplicitlyDeclared: false })
                    consumingDestNames.Add(member.Name);
            }
        }

        foreach (var (profileClass, profileMethod) in FindCompatibleProfileMethods(sourceType, destType, profileClasses, compilation))
        {
            var options = ReadMatchOptions(profileMethod);
            if (profileMethod.Parameters[0].Type is not INamedTypeSymbol profileSrc) continue;
            if ((options.IsUpdate ? profileMethod.Parameters[1].Type : profileMethod.ReturnType) is not INamedTypeSymbol profileDest) continue;

            var profileAssembly = profileClass.ContainingAssembly;
            var profileSrcMembers = CollectMembers(profileSrc, options.IncludeFields, isSourceSide: true, profileAssembly).Members;
            var profileDestMembers = CollectMembers(profileDest, options.IncludeFields, isSourceSide: false, profileAssembly).Members;
            // The profile's mappers bind constructor parameters too (record PageDto<TOut>(TOut Value)), as in the generator
            var profileMappers = GetMappers(profileMethod);
            ICollection<string> profileBoundKeys = options.IsUpdate
                ? Array.Empty<string>()
                : SelectConstructor(profileDest, profileSrcMembers, profileAssembly, profileMappers).BoundKeys();
            var profileUses = GetForgeUsesClasses(profileClass);

            foreach (var destMember in profileDestMembers.Values)
            {
                var decision = DecideMember(
                    destMember, profileSrc, profileDest, profileSrcMembers, profileBoundKeys, options,
                    profileClass, profileUses, compilation, profileMethod.Parameters[0].Name, profileMappers);
                if (!decision.Assigns) continue;
                if (!consumingDestNames.Contains(destMember.Name)) continue;                      // FKF539
                if (constructorBoundKeys.Contains(destMember.Name.ToLowerInvariant())) continue;  // FKF540
                if (isUpdate && decision.IsInitOnly) continue;                                     // FKF541
                if (MappersUsedBy(decision).Any(m => FindConsumingMapper(m, consumingMappers ?? Array.Empty<TypeMapper>()) == null))
                    continue;                                                                      // FKF547

                // An earlier profile's assignment of the same member wins (FKF542)
                if (!result.AssignedDestNames.Add(destMember.Name)) continue;
                if (decision.ReadSourceKey != null)
                    result.ReadSourceKeyByDestName[destMember.Name] = decision.ReadSourceKey;
            }
        }
        return result;
    }

    // ─── Constructor selection ────────────────────────────────────────────────

    /// <summary>
    /// How a create method constructs the destination. The generator emits the constructor call and its
    /// diagnostics (FKF500–FKF503); the analyzer uses <see cref="ConstructorSelection.BoundKeys"/> so it
    /// doesn't report members the constructor already sets.
    /// <list type="number">
    /// <item>Abstract classes, interfaces and static classes: <see cref="ConstructionOutcome.NotInstantiable"/>.</item>
    /// <item>Only constructors generated code can call count (<see cref="IsAccessibleFromForge"/>); none →
    /// <see cref="ConstructionOutcome.NoAccessibleConstructor"/>.</item>
    /// <item>A parameterless constructor wins outright.</item>
    /// <item>Otherwise a constructor is viable when every parameter binds to a source member: lookup key is the
    /// parameter's <c>[ForgeMap]</c> name or its name, and the types match per <see cref="BindConstructorParameter"/>.
    /// One viable → <see cref="ConstructionOutcome.Parameterized"/>; several → <see cref="ConstructionOutcome.Ambiguous"/>;
    /// none → <see cref="ConstructionOutcome.Unsatisfied"/>, with the unbindable parameters listed when there is a
    /// single candidate constructor.</item>
    /// </list>
    /// </summary>
    public static ConstructorSelection SelectConstructor(
        INamedTypeSymbol destType,
        IReadOnlyDictionary<string, CollectedMember> sourceMembers,
        IAssemblySymbol? forgeAssembly,
        IReadOnlyList<TypeMapper>? mappers = null)
    {
        if (destType.IsAbstract || destType.IsStatic || destType.TypeKind == TypeKind.Interface)
            return new ConstructorSelection(ConstructionOutcome.NotInstantiable);

        var candidates = destType.InstanceConstructors
            .Where(c => IsAccessibleFromForge(c, forgeAssembly))
            .ToList();
        if (candidates.Count == 0)
            return new ConstructorSelection(ConstructionOutcome.NoAccessibleConstructor);

        var parameterless = candidates.FirstOrDefault(c => c.Parameters.Length == 0);
        if (parameterless != null)
            return new ConstructorSelection(ConstructionOutcome.Parameterless, parameterless);

        var viable = new List<(IMethodSymbol Ctor, List<ConstructorBinding> Bindings)>();
        List<IParameterSymbol>? firstMissing = null;
        foreach (var ctor in candidates)
        {
            var bindings = new List<ConstructorBinding>();
            var missing = new List<IParameterSymbol>();
            foreach (var param in ctor.Parameters)
            {
                var key = (GetForgeMapName(param) ?? param.Name).ToLowerInvariant();
                if (sourceMembers.TryGetValue(key, out var source) &&
                    BindConstructorParameter(source.Type, param.Type, mappers, out var mapper) is ConstructorArgumentKind kind)
                    bindings.Add(new ConstructorBinding(param, source, kind, mapper));
                else
                    missing.Add(param);
            }
            if (missing.Count == 0)
                viable.Add((ctor, bindings));
            else
                firstMissing ??= missing;
        }

        if (viable.Count == 1)
            return new ConstructorSelection(ConstructionOutcome.Parameterized, viable[0].Ctor, viable[0].Bindings);
        if (viable.Count > 1)
            return new ConstructorSelection(ConstructionOutcome.Ambiguous);
        return new ConstructorSelection(ConstructionOutcome.Unsatisfied,
            missingParameters: candidates.Count == 1 ? firstMissing : null);
    }

    /// <summary>
    /// Whether a source member of type <paramref name="sourceType"/> can be passed for a constructor parameter
    /// of type <paramref name="parameterType"/>, and how: the same type (nullable reference annotations ignored,
    /// see <see cref="TypeIdentity"/>) or <c>T</c> → <c>T?</c> pass directly; <c>T?</c> → <c>T</c> unwraps; a mapper
    /// parameter of a generic forge method (<paramref name="mappers"/>) maps it (<paramref name="mapper"/>).
    /// Null when it can't.
    /// </summary>
    public static ConstructorArgumentKind? BindConstructorParameter(ITypeSymbol sourceType, ITypeSymbol parameterType)
        => BindConstructorParameter(sourceType, parameterType, null, out _);

    /// <inheritdoc cref="BindConstructorParameter(ITypeSymbol, ITypeSymbol)"/>
    public static ConstructorArgumentKind? BindConstructorParameter(
        ITypeSymbol sourceType, ITypeSymbol parameterType, IReadOnlyList<TypeMapper>? mappers, out TypeMapper? mapper)
    {
        mapper = null;
        if (TypeIdentity(sourceType) == TypeIdentity(parameterType))
            return ConstructorArgumentKind.Direct;
        if (NullableUnderlying(sourceType) is ITypeSymbol srcInner && TypeIdentity(srcInner) == TypeIdentity(parameterType))
            return ConstructorArgumentKind.UnwrapNullable;
        if (NullableUnderlying(parameterType) is ITypeSymbol paramInner && TypeIdentity(paramInner) == TypeIdentity(sourceType))
            return ConstructorArgumentKind.Direct;
        mapper = FindMapper(mappers, sourceType, parameterType);
        if (mapper != null)
            return ConstructorArgumentKind.Mapper;
        return null;
    }

    private static ITypeSymbol? NullableUnderlying(ITypeSymbol type)
        => type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
           type is INamedTypeSymbol { TypeArguments.Length: 1 } named
            ? named.TypeArguments[0]
            : null;

    // ─── Method lookup: [ForgeUses] classes, converters, nested forge methods ──

    private const string ForgeAttributeName = "FreakyKit.Forge.ForgeAttribute";
    private const string ForgeUsesAttributeName = "FreakyKit.Forge.ForgeUsesAttribute";
    private const string ForgeConverterAttributeName = "FreakyKit.Forge.ForgeConverterAttribute";

    /// <summary>
    /// The <c>[ForgeUses]</c> classes of a forge class, in declaration order: named types that carry
    /// <c>[Forge]</c> and aren't the class itself. The generator validates the attribute separately
    /// (FKF520–FKF522, cycles) and generates nothing for the class when it is invalid, so for a class that
    /// generates, this is exactly the list it searches.
    /// </summary>
    public static IReadOnlyList<INamedTypeSymbol> GetForgeUsesClasses(INamedTypeSymbol forgeClass)
        => GetReferencedForgeClasses(forgeClass, ForgeUsesAttributeName);

    private static IReadOnlyList<INamedTypeSymbol> GetReferencedForgeClasses(INamedTypeSymbol forgeClass, string attributeName)
    {
        var result = new List<INamedTypeSymbol>();
        var attr = forgeClass.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == attributeName);
        if (attr == null || attr.ConstructorArguments.Length == 0 || attr.ConstructorArguments[0].Kind != TypedConstantKind.Array)
            return result;

        foreach (var value in attr.ConstructorArguments[0].Values)
        {
            if (value.Value is not INamedTypeSymbol used) continue;
            if (SymbolEqualityComparer.Default.Equals(used, forgeClass)) continue;
            if (!used.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == ForgeAttributeName)) continue;
            result.Add(used);
        }
        return result;
    }

    /// <summary>
    /// The <c>[ForgeConverter]</c> method that converts <paramref name="sourceType"/> to
    /// <paramref name="destType"/> (types compared by <see cref="TypeIdentity"/>): first on the forge class
    /// itself (any accessibility — the generated code lives there), then on <paramref name="usedClasses"/> in
    /// order (only converters the forge assembly can call). The first match wins. Null when there is none.
    /// </summary>
    public static ForgeMethodMatch? FindConverter(
        INamedTypeSymbol forgeClass,
        ITypeSymbol sourceType,
        ITypeSymbol destType,
        IReadOnlyList<INamedTypeSymbol> usedClasses)
    {
        var src = TypeIdentity(sourceType);
        var dest = TypeIdentity(destType);

        bool IsConverter(IMethodSymbol m) =>
            m.IsStatic && !m.ReturnsVoid && m.Parameters.Length == 1 &&
            m.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == ForgeConverterAttributeName) &&
            TypeIdentity(m.Parameters[0].Type) == src &&
            TypeIdentity(m.ReturnType) == dest;

        foreach (var m in forgeClass.GetMembers().OfType<IMethodSymbol>())
        {
            if (IsConverter(m))
                return new ForgeMethodMatch(m, usedClass: null, Array.Empty<(INamedTypeSymbol, IMethodSymbol)>());
        }

        var forgeAssembly = forgeClass.ContainingAssembly;
        foreach (var used in usedClasses)
        {
            foreach (var m in used.GetMembers().OfType<IMethodSymbol>())
            {
                if (IsConverter(m) && IsAccessibleFromForge(m, forgeAssembly))
                    return new ForgeMethodMatch(m, used, Array.Empty<(INamedTypeSymbol, IMethodSymbol)>());
            }
        }
        return null;
    }

    /// <summary>
    /// The forge method (a static partial method) that maps <paramref name="sourceType"/> to
    /// <paramref name="destType"/> (types compared by <see cref="TypeIdentity"/>), for nested forging: first on
    /// the forge class itself (any accessibility), then on <paramref name="usedClasses"/> in order (only methods
    /// the forge assembly can call). A local match wins outright.
    /// Otherwise the first match in the used classes wins and every later match is listed in
    /// <see cref="ForgeMethodMatch.Shadowed"/> (the generator reports them as FKF523). Null when there is none.
    /// </summary>
    public static ForgeMethodMatch? FindNestedForge(
        INamedTypeSymbol forgeClass,
        ITypeSymbol sourceType,
        ITypeSymbol destType,
        IReadOnlyList<INamedTypeSymbol> usedClasses)
    {
        var src = TypeIdentity(sourceType);
        var dest = TypeIdentity(destType);

        // Generic methods aren't nested forge methods: the call couldn't supply their type arguments, and a
        // type parameter only matches another method's type parameter of the same name by accident
        bool IsNestedForge(IMethodSymbol m) =>
            m.IsStatic && m.Parameters.Length == 1 && !m.IsGenericMethod &&
            (m.IsPartialDefinition || m.PartialDefinitionPart != null) &&
            TypeIdentity(m.Parameters[0].Type) == src &&
            TypeIdentity(m.ReturnType) == dest;

        foreach (var m in forgeClass.GetMembers().OfType<IMethodSymbol>())
        {
            if (IsNestedForge(m))
                return new ForgeMethodMatch(m, usedClass: null, Array.Empty<(INamedTypeSymbol, IMethodSymbol)>());
        }

        var forgeAssembly = forgeClass.ContainingAssembly;
        IMethodSymbol? first = null;
        INamedTypeSymbol? firstClass = null;
        var shadowed = new List<(INamedTypeSymbol, IMethodSymbol)>();
        foreach (var used in usedClasses)
        {
            foreach (var m in used.GetMembers().OfType<IMethodSymbol>())
            {
                // The call is emitted in the forge class, so a private method of another class can't be used
                if (!IsNestedForge(m) || !IsAccessibleFromForge(m, forgeAssembly)) continue;
                if (first == null)
                {
                    first = m;
                    firstClass = used;
                }
                else
                {
                    shadowed.Add((used, m));
                }
            }
        }
        return first == null ? null : new ForgeMethodMatch(first, firstClass, shadowed);
    }

    // ─── Flattening ───────────────────────────────────────────────────────────

    public const int MaxFlatteningDepth = 10;

    /// <summary>Outcome of resolving a destination member through flattening.</summary>
    public sealed class FlatteningResolution
    {
        /// <summary>True when exactly one path was selected (possibly with <see cref="Ambiguous"/> set).</summary>
        public bool Resolved { get; internal set; }
        /// <summary>Null-safe access expression, e.g. <c>source.Address?.City</c>.</summary>
        public string Expression { get; internal set; } = "";
        /// <summary>Navigation levels of the selected path (<c>Address.City</c> = 1).</summary>
        public int Depth { get; internal set; }
        /// <summary>Selected path, e.g. <c>Address.City</c>.</summary>
        public string? Path { get; internal set; }
        /// <summary>First segment of the selected path (the source member it reads through).</summary>
        public string? FirstSegment { get; internal set; }
        /// <summary>The source property of the first segment (its <c>[ForgeMap]</c> name is its lookup key).</summary>
        public IPropertySymbol? FirstSegmentProperty { get; internal set; }
        /// <summary>More than one complete path resolves (FKF530).</summary>
        public bool Ambiguous { get; internal set; }
        /// <summary>A candidate branch passed <see cref="MaxFlatteningDepth"/> (FKF532).</summary>
        public bool DepthExceeded { get; internal set; }
        /// <summary>When nothing resolved: first nested path that matched by name but not type (FKF544).</summary>
        public string? TypeMismatchPath { get; internal set; }
        public ITypeSymbol? TypeMismatchType { get; internal set; }
    }

    private sealed class Candidate
    {
        public string Expression = "";
        public int Depth;
        public List<string> Parts = new();
        public IPropertySymbol? First;
    }

    /// <summary>
    /// Resolves a flattened source path for a destination member (dest <c>AddressCity</c> →
    /// <c>source.Address?.City</c>).
    /// <list type="bullet">
    /// <item>A candidate is a path whose segments concatenate (case-insensitively) to the full key and
    /// whose leaf type equals <paramref name="destMemberType"/> (ignoring nullable reference annotations).
    /// Prefixes that dead-end or end in a type mismatch aren't candidates.</item>
    /// <item>A path has at least two segments. A single-segment match is a direct mapping, which
    /// <c>CollectMembers</c> decides (it may have excluded the property on purpose: a <c>[ForgeMap]</c>
    /// rename, an inaccessible getter).</item>
    /// <item>Properties are read from the type and its base types. Every segment must be accessible from the
    /// forge assembly with an accessible getter (<paramref name="forgeAssembly"/>); <c>[ForgeIgnore]</c>d
    /// source properties are skipped. Self-referential paths (<c>Node.Parent.Parent.Name</c>) are allowed —
    /// every step consumes a non-empty prefix of the key, so the search terminates.</item>
    /// <item>Selection: depth-first, longest property name first at each level (ties: ordinal name);
    /// the first candidate wins. More than one candidate sets <see cref="FlatteningResolution.Ambiguous"/>.</item>
    /// <item>If any branch passes <see cref="MaxFlatteningDepth"/>, uniqueness can't be proven: not
    /// resolved, <see cref="FlatteningResolution.DepthExceeded"/> set.</item>
    /// </list>
    /// </summary>
    public static FlatteningResolution ResolveFlattening(
        INamedTypeSymbol sourceType,
        string destKeyLower,
        ITypeSymbol destMemberType,
        string sourceParamName,
        IAssemblySymbol? forgeAssembly)
    {
        var result = new FlatteningResolution();
        var candidates = new List<Candidate>();
        var typeMismatches = new List<(string Path, ITypeSymbol Type)>();
        bool depthExceeded = false;

        Collect(sourceType, destKeyLower, TypeIdentity(destMemberType), sourceParamName, forgeAssembly, currentAccess: "",
            depth: 0, new List<string>(), first: null, typeMismatches, candidates, ref depthExceeded);

        result.DepthExceeded = depthExceeded;
        if (depthExceeded || candidates.Count == 0)
        {
            if (!depthExceeded)
            {
                // Top-level (single-segment) matches aren't flattening; other diagnostics cover them.
                foreach (var mismatch in typeMismatches)
                {
                    if (mismatch.Path.IndexOf('.') < 0) continue;
                    result.TypeMismatchPath = mismatch.Path;
                    result.TypeMismatchType = mismatch.Type;
                    break;
                }
            }
            return result;
        }

        var selected = candidates[0];
        result.Resolved = true;
        result.Ambiguous = candidates.Count > 1;
        result.Expression = selected.Expression;
        result.Depth = selected.Depth;
        result.Path = string.Join(".", selected.Parts);
        result.FirstSegment = selected.Parts[0];
        result.FirstSegmentProperty = selected.First;
        return result;
    }

    private static void Collect(
        INamedTypeSymbol currentType,
        string remainingKeyLower,
        string destTypeIdentity,
        string sourceParamName,
        IAssemblySymbol? forgeAssembly,
        string currentAccess,
        int depth,
        List<string> pathParts,
        IPropertySymbol? first,
        List<(string Path, ITypeSymbol Type)> typeMismatches,
        List<Candidate> candidates,
        ref bool depthExceeded)
    {
        var prefixMatches = new List<IPropertySymbol>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in MembersIncludingInherited(currentType))
        {
            if (member.IsStatic || member is not IPropertySymbol prop || prop.IsIndexer)
                continue;
            // An inaccessible property doesn't hide an accessible base property of the same name
            if (!IsAccessibleFromForge(prop, forgeAssembly))
                continue;
            // The most-derived accessible declaration wins, readable or not (a `new` property with a
            // protected getter hides the base one, and reading it wouldn't compile)
            if (!seenNames.Add(prop.Name))
                continue;
            if (!IsReadableFromForge(prop, forgeAssembly))
                continue;
            if (IsIgnored(prop, isSourceSide: true))
                continue;
            if (remainingKeyLower.StartsWith(prop.Name.ToLowerInvariant(), StringComparison.Ordinal))
                prefixMatches.Add(prop);
        }

        if (prefixMatches.Count == 0)
            return;

        // Past the limit with a path that could still continue: report overflow instead of exploring.
        if (depth > MaxFlatteningDepth)
        {
            depthExceeded = true;
            return;
        }

        foreach (var prop in prefixMatches
                     .OrderByDescending(p => p.Name.Length)
                     .ThenBy(p => p.Name, StringComparer.Ordinal))
        {
            var memberNameLower = prop.Name.ToLowerInvariant();

            // ?. on reference types (may be null), . on value types
            var access = string.IsNullOrEmpty(currentAccess)
                ? $"{sourceParamName}.{prop.Name}"
                : currentAccess + (currentType.IsReferenceType ? $"?.{prop.Name}" : $".{prop.Name}");
            var parts = new List<string>(pathParts) { prop.Name };
            var firstSegment = first ?? prop;

            if (memberNameLower == remainingKeyLower)
            {
                // Single-segment matches are direct mappings, decided by CollectMembers, not flattening
                if (depth == 0)
                    continue;
                if (TypeIdentity(prop.Type) == destTypeIdentity)
                    candidates.Add(new Candidate { Expression = access, Depth = depth, Parts = parts, First = firstSegment });
                else
                    typeMismatches.Add((string.Join(".", parts), prop.Type));
                continue;
            }

            if (prop.Type is INamedTypeSymbol nestedType)
            {
                Collect(nestedType, remainingKeyLower.Substring(memberNameLower.Length), destTypeIdentity,
                    sourceParamName, forgeAssembly, access, depth + 1, parts, firstSegment, typeMismatches, candidates,
                    ref depthExceeded);
            }
        }
    }
}

/// <summary>Why <see cref="ForgeMatching.CollectMembers"/> left a member out.</summary>
internal enum MemberSkipReason
{
    /// <summary>Generated code can't access the member (private, protected, internal to another assembly).</summary>
    Inaccessible,
    /// <summary><c>[ForgeIgnore]</c> applies on this side.</summary>
    Ignored,
    /// <summary>Source property with no getter, or a getter generated code can't call.</summary>
    NoReadableGetter,
    /// <summary>A field, and fields aren't included.</summary>
    FieldsExcluded,
    /// <summary>Another member (declared earlier, or more derived) already claimed the key.</summary>
    DuplicateKey,
}

/// <summary>A member that takes part in matching under <see cref="Key"/>.</summary>
internal sealed class CollectedMember
{
    public CollectedMember(ISymbol symbol, string key, ITypeSymbol type, bool isField, string? mapName, bool isDeclaredOnType)
    {
        Symbol = symbol;
        Key = key;
        Type = type;
        IsField = isField;
        MapName = mapName;
        IsDeclaredOnType = isDeclaredOnType;
    }

    /// <summary>The property or field (possibly declared on a base type).</summary>
    public ISymbol Symbol { get; }
    /// <summary>Lookup key: <c>[ForgeMap]</c> name or member name, lower-case.</summary>
    public string Key { get; }
    public ITypeSymbol Type { get; }
    /// <summary>The member's own name (what generated code writes).</summary>
    public string Name => Symbol.Name;
    public bool IsField { get; }
    /// <summary>The <c>[ForgeMap]</c> name, or null.</summary>
    public string? MapName { get; }
    /// <summary>Declared on the collected type itself rather than inherited.</summary>
    public bool IsDeclaredOnType { get; }
}

/// <summary>A member <see cref="ForgeMatching.CollectMembers"/> left out, and why.</summary>
internal sealed class SkippedMember
{
    public SkippedMember(ISymbol symbol, string key, string? mapName, MemberSkipReason reason, bool isDeclaredOnType)
    {
        Symbol = symbol;
        Key = key;
        MapName = mapName;
        Reason = reason;
        IsDeclaredOnType = isDeclaredOnType;
    }

    public ISymbol Symbol { get; }
    public string Key { get; }
    public string Name => Symbol.Name;
    /// <summary>The <c>[ForgeMap]</c> name, or null.</summary>
    public string? MapName { get; }
    public MemberSkipReason Reason { get; }
    /// <summary>Declared on the collected type itself rather than inherited.</summary>
    public bool IsDeclaredOnType { get; }
}

/// <summary>Result of <see cref="ForgeMatching.CollectMembers"/>.</summary>
internal sealed class MemberCollection
{
    public MemberCollection(Dictionary<string, CollectedMember> members, List<SkippedMember> skipped)
    {
        Members = members;
        Skipped = skipped;
    }

    /// <summary>Key → member. Mutable so callers can work with it as their member map.</summary>
    public Dictionary<string, CollectedMember> Members { get; }
    /// <summary>Members left out, in the order they were encountered (declared type first).</summary>
    public IReadOnlyList<SkippedMember> Skipped { get; }
}

/// <summary>A method found by <see cref="ForgeMatching.FindConverter"/> or <see cref="ForgeMatching.FindNestedForge"/>.</summary>
internal sealed class ForgeMethodMatch
{
    public ForgeMethodMatch(IMethodSymbol method, INamedTypeSymbol? usedClass, IReadOnlyList<(INamedTypeSymbol Class, IMethodSymbol Method)> shadowed)
    {
        Method = method;
        UsedClass = usedClass;
        Shadowed = shadowed;
    }

    public IMethodSymbol Method { get; }
    /// <summary>The <c>[ForgeUses]</c> class the method was found on, or null when it is on the forge class itself.</summary>
    public INamedTypeSymbol? UsedClass { get; }
    /// <summary>Later matches in <c>[ForgeUses]</c> classes that lost to <see cref="Method"/>.</summary>
    public IReadOnlyList<(INamedTypeSymbol Class, IMethodSymbol Method)> Shadowed { get; }

    /// <summary>
    /// How generated code in the forge class calls the method: the bare name for a local method, the
    /// <c>global::</c>-qualified class name plus method name for one on a <c>[ForgeUses]</c> class.
    /// </summary>
    public string CallName => UsedClass == null
        ? Method.Name
        : $"{UsedClass.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}.{Method.Name}";
}

/// <summary>Outcome of <see cref="ForgeMatching.SelectConstructor"/>.</summary>
internal enum ConstructionOutcome
{
    /// <summary>Abstract class, interface or static class (FKF503).</summary>
    NotInstantiable,
    /// <summary>No constructor generated code can call (FKF502).</summary>
    NoAccessibleConstructor,
    /// <summary>An accessible parameterless constructor.</summary>
    Parameterless,
    /// <summary>Exactly one accessible constructor whose parameters all bind to source members.</summary>
    Parameterized,
    /// <summary>More than one such constructor (FKF500).</summary>
    Ambiguous,
    /// <summary>No accessible constructor can be satisfied (FKF501 with one candidate, FKF502 otherwise).</summary>
    Unsatisfied,
}

/// <summary>How a source member is passed to a constructor parameter.</summary>
internal enum ConstructorArgumentKind
{
    /// <summary>As is (same type, or <c>T</c> into <c>T?</c>).</summary>
    Direct,
    /// <summary><c>T?</c> into <c>T</c>: needs unwrapping (or a <c>[ForgeMap(DefaultValue)]</c> fallback).</summary>
    UnwrapNullable,
    /// <summary>Through a mapper parameter of a generic forge method (<see cref="ConstructorBinding.Mapper"/>).</summary>
    Mapper,
}

/// <summary>A constructor parameter and the source member that supplies it.</summary>
internal sealed class ConstructorBinding
{
    public ConstructorBinding(IParameterSymbol parameter, CollectedMember source, ConstructorArgumentKind kind, TypeMapper? mapper = null)
    {
        Parameter = parameter;
        Source = source;
        Kind = kind;
        Mapper = mapper;
    }

    public IParameterSymbol Parameter { get; }
    public CollectedMember Source { get; }
    public ConstructorArgumentKind Kind { get; }
    /// <summary><see cref="ConstructorArgumentKind.Mapper"/>: the mapper that converts the source member.</summary>
    public TypeMapper? Mapper { get; }
}

/// <summary>Result of <see cref="ForgeMatching.SelectConstructor"/>.</summary>
internal sealed class ConstructorSelection
{
    private static readonly IReadOnlyList<ConstructorBinding> NoBindings = Array.Empty<ConstructorBinding>();

    public ConstructorSelection(
        ConstructionOutcome outcome,
        IMethodSymbol? constructor = null,
        IReadOnlyList<ConstructorBinding>? bindings = null,
        IReadOnlyList<IParameterSymbol>? missingParameters = null)
    {
        Outcome = outcome;
        Constructor = constructor;
        Bindings = bindings ?? NoBindings;
        MissingParameters = missingParameters;
    }

    public ConstructionOutcome Outcome { get; }
    /// <summary>The selected constructor (parameterless or parameterized outcomes).</summary>
    public IMethodSymbol? Constructor { get; }
    /// <summary>Parameter bindings of a parameterized constructor, in parameter order.</summary>
    public IReadOnlyList<ConstructorBinding> Bindings { get; }
    /// <summary>
    /// For <see cref="ConstructionOutcome.Unsatisfied"/> with a single candidate constructor: its parameters that
    /// no source member supplies (FKF501 each). Null otherwise.
    /// </summary>
    public IReadOnlyList<IParameterSymbol>? MissingParameters { get; }

    /// <summary>Lower-case names of the parameters the selected constructor sets (empty unless parameterized).</summary>
    public HashSet<string> BoundKeys()
    {
        var keys = new HashSet<string>();
        foreach (var b in Bindings)
            keys.Add(b.Parameter.Name.ToLowerInvariant());
        return keys;
    }
}

/// <summary>Matching options of a forge method (<see cref="ForgeMatching.ReadMatchOptions"/>).</summary>
internal sealed class MatchOptions
{
    public MatchOptions(bool includeFields, bool allowNested, bool allowFlattening, bool isUpdate)
    {
        IncludeFields = includeFields;
        AllowNested = allowNested;
        AllowFlattening = allowFlattening;
        IsUpdate = isUpdate;
    }

    public bool IncludeFields { get; }
    public bool AllowNested { get; }
    public bool AllowFlattening { get; }
    /// <summary>Update shape (void, source + destination).</summary>
    public bool IsUpdate { get; }
}

/// <summary>How a matched source/destination pair maps (<see cref="ForgeMatching.ClassifyPair"/>).</summary>
internal enum PairStrategy
{
    SameType,
    Nullable,
    Enum,
    EnumString,
    Dictionary,
    Collection,
    Converter,
    ImplicitConversion,
    /// <summary>A mapper parameter of a generic forge method (<see cref="PairDecision.Mapper"/>).</summary>
    Mapper,
    Nested,
    /// <summary>A nested forge method would map it, but <c>AllowNestedForging</c> is off: skipped (FKF300).</summary>
    NestedDisabled,
    /// <summary>Nothing maps it (FKF200).</summary>
    Incompatible,
}

/// <summary>How collection elements or dictionary values map.</summary>
internal enum ElementStrategy
{
    Same,
    Nested,
    Converter,
    /// <summary>A mapper parameter of a generic forge method (<see cref="ElementMapping.Mapper"/>).</summary>
    Mapper,
}

/// <summary>Element / value mapping of a collection or dictionary pair.</summary>
internal sealed class ElementMapping
{
    public ElementMapping(ElementStrategy strategy, ForgeMethodMatch? method, TypeMapper? mapper = null)
    {
        Strategy = strategy;
        Method = method;
        Mapper = mapper;
    }

    public ElementStrategy Strategy { get; }
    /// <summary>The nested forge method or converter applied to each element (null for <see cref="ElementStrategy.Same"/> and <see cref="ElementStrategy.Mapper"/>).</summary>
    public ForgeMethodMatch? Method { get; }
    /// <summary><see cref="ElementStrategy.Mapper"/>: the mapper applied to each element.</summary>
    public TypeMapper? Mapper { get; }
    /// <summary>How generated code calls the element mapping (null for <see cref="ElementStrategy.Same"/>).</summary>
    public string? CallName => Mapper?.Name ?? Method?.CallName;
}

/// <summary>Result of <see cref="ForgeMatching.ClassifyPair"/>.</summary>
internal sealed class PairDecision
{
    public PairDecision(
        PairStrategy strategy,
        bool nullableUnwrap = false,
        bool isLossy = false,
        ForgeMethodMatch? method = null,
        ElementMapping? element = null,
        ITypeSymbol? sourceElement = null,
        ITypeSymbol? destElement = null,
        bool viaElement = false,
        TypeMapper? mapper = null)
    {
        Strategy = strategy;
        Mapper = mapper;
        NullableUnwrap = nullableUnwrap;
        IsLossy = isLossy;
        Method = method;
        Element = element;
        SourceElement = sourceElement;
        DestElement = destElement;
        ViaElement = viaElement;
    }

    public PairStrategy Strategy { get; }
    /// <summary><see cref="PairStrategy.Nullable"/>: <c>T?</c> → <c>T</c> (otherwise <c>T</c> → <c>T?</c>).</summary>
    public bool NullableUnwrap { get; }
    /// <summary><see cref="PairStrategy.ImplicitConversion"/> that may lose precision (FKF203).</summary>
    public bool IsLossy { get; }
    /// <summary>Converter (<see cref="PairStrategy.Converter"/>) or nested forge method (<see cref="PairStrategy.Nested"/>,
    /// <see cref="PairStrategy.NestedDisabled"/> — for the element when <see cref="ViaElement"/>).</summary>
    public ForgeMethodMatch? Method { get; }
    /// <summary><see cref="PairStrategy.Dictionary"/> / <see cref="PairStrategy.Collection"/>: how values / elements map.</summary>
    public ElementMapping? Element { get; }
    public ITypeSymbol? SourceElement { get; }
    public ITypeSymbol? DestElement { get; }
    /// <summary><see cref="PairStrategy.NestedDisabled"/> because of a collection element or dictionary value.</summary>
    public bool ViaElement { get; }
    /// <summary><see cref="PairStrategy.Mapper"/>: the mapper that converts the member.</summary>
    public TypeMapper? Mapper { get; }

    /// <summary>The generated code assigns the member.</summary>
    public bool Maps => Strategy != PairStrategy.NestedDisabled && Strategy != PairStrategy.Incompatible;
}

/// <summary>Result of <see cref="ForgeMatching.CollectProfileAssignments"/>.</summary>
internal sealed class ProfileAssignments
{
    /// <summary>Destination member names (declared names, case-insensitive) a profile assigns.</summary>
    public HashSet<string> AssignedDestNames { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Lookup key of the source member each assignment reads, by destination member name (the first profile's
    /// assignment, as the generator's merge keeps). A member the consuming method assigns itself keeps its own
    /// assignment, so callers count a read only for members the profile assignment is kept for.
    /// </summary>
    public Dictionary<string, string> ReadSourceKeyByDestName { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Outcome of <see cref="ForgeMatching.DecideMember"/>.</summary>
internal enum MemberDecisionKind
{
    /// <summary>Set through the selected constructor.</summary>
    ConstructorBound,
    /// <summary>No setter generated code can call, or a readonly/const field (FKF107 when a source member matches).</summary>
    ReadOnly,
    /// <summary><c>init</c>-only in an update method (FKF107 when a source member matches).</summary>
    InitOnlyInUpdate,
    /// <summary>A source member has the key; see <see cref="MemberDecision.Pair"/>.</summary>
    Matched,
    /// <summary>Mapped through a flattened source path.</summary>
    Flattened,
    /// <summary>No source member and no flattened path (FKF100).</summary>
    Unmatched,
}

/// <summary>Result of <see cref="ForgeMatching.DecideMember"/>.</summary>
internal sealed class MemberDecision
{
    public MemberDecision(
        MemberDecisionKind kind,
        CollectedMember destination,
        CollectedMember? source,
        PairDecision? pair = null,
        ForgeMatching.FlatteningResolution? flattening = null,
        bool isInitOnly = false)
    {
        Kind = kind;
        Destination = destination;
        Source = source;
        Pair = pair;
        Flattening = flattening;
        IsInitOnly = isInitOnly;
    }

    public MemberDecisionKind Kind { get; }
    public CollectedMember Destination { get; }
    /// <summary>The source member with the destination's key, if any.</summary>
    public CollectedMember? Source { get; }
    /// <summary><see cref="MemberDecisionKind.Matched"/>: how the pair maps.</summary>
    public PairDecision? Pair { get; }
    /// <summary>Flattening result when flattening was tried (resolved for <see cref="MemberDecisionKind.Flattened"/>;
    /// for <see cref="MemberDecisionKind.Unmatched"/> it carries depth-limit / type-mismatch details).</summary>
    public ForgeMatching.FlatteningResolution? Flattening { get; }
    /// <summary>The destination member has an <c>init</c> setter.</summary>
    public bool IsInitOnly { get; }

    /// <summary>The generated code assigns the member in the method body (not through the constructor).</summary>
    public bool Assigns => Kind == MemberDecisionKind.Flattened ||
                           (Kind == MemberDecisionKind.Matched && Pair!.Maps);

    /// <summary>Key of the source member the mapping reads (direct match or first flattened segment), or null.</summary>
    public string? ReadSourceKey => Kind switch
    {
        MemberDecisionKind.Flattened when Flattening?.FirstSegmentProperty is IPropertySymbol first
            => (ForgeMatching.GetForgeMapName(first) ?? first.Name).ToLowerInvariant(),
        MemberDecisionKind.Matched => Source?.Key,
        MemberDecisionKind.ConstructorBound => Source?.Key,
        _ => null,
    };
}

/// <summary>A mapper parameter of a generic forge method (<see cref="ForgeMatching.GetMappers"/>): a <c>Func&lt;From, To&gt;</c>.</summary>
internal sealed class TypeMapper
{
    public TypeMapper(IParameterSymbol parameter, ITypeSymbol from, ITypeSymbol to)
    {
        Parameter = parameter;
        From = from;
        To = to;
    }

    public IParameterSymbol Parameter { get; }
    public ITypeSymbol From { get; }
    public ITypeSymbol To { get; }
    /// <summary>The parameter name as generated code writes it (keywords escaped: <c>@class</c>).</summary>
    public string Name => ForgeMatching.EscapeIdentifier(Parameter.Name);
}
