// Shared matching rules, compiled into BOTH the generator and the analyzer (linked source, see the
// <Compile Include="..\Shared\**\*.cs" /> items in their .csproj files). Anything that decides whether
// or how a member maps lives here, so the analyzer's diagnostics can't disagree with generated code.
// Keep it free of generator- or analyzer-specific types.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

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
