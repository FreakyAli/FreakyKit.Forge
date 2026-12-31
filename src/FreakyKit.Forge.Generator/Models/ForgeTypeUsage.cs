using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace FreakyKit.Forge.Generator.Models;

/// <summary>
/// The types one forge class maps from and to, as type keys (identity of the generic definition, nullable
/// annotations ignored). Built once per forge class per compilation, so the FKF527/FKF528 checks are set lookups
/// instead of a scan of every syntax tree per attribute.
/// </summary>
internal sealed class ForgeTypeUsage : IEquatable<ForgeTypeUsage>
{
    public ForgeTypeUsage(string[] sourceKeys, string[] destinationKeys, string[] flatteningReachableKeys)
    {
        SourceKeys = sourceKeys;
        DestinationKeys = destinationKeys;
        FlatteningReachableKeys = flatteningReachableKeys;
    }

    /// <summary>Types some forge method of the class maps from (sorted).</summary>
    public string[] SourceKeys { get; }
    /// <summary>Types some forge method of the class maps to (sorted).</summary>
    public string[] DestinationKeys { get; }
    /// <summary>Types a flattening path of an <c>AllowFlattening</c> method can pass through (sorted).</summary>
    public string[] FlatteningReachableKeys { get; }

    public bool Equals(ForgeTypeUsage? other)
        => other is not null
           && SourceKeys.SequenceEqual(other.SourceKeys)
           && DestinationKeys.SequenceEqual(other.DestinationKeys)
           && FlatteningReachableKeys.SequenceEqual(other.FlatteningReachableKeys);

    public override bool Equals(object? obj) => Equals(obj as ForgeTypeUsage);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = 17;
            foreach (var k in SourceKeys) hash = hash * 31 + k.GetHashCode();
            hash = hash * 31 + 1;
            foreach (var k in DestinationKeys) hash = hash * 31 + k.GetHashCode();
            hash = hash * 31 + 2;
            foreach (var k in FlatteningReachableKeys) hash = hash * 31 + k.GetHashCode();
            return hash;
        }
    }
}

/// <summary>The union of every forge class's <see cref="ForgeTypeUsage"/> in the compilation.</summary>
internal sealed class ForgeTypeUsageIndex : IEquatable<ForgeTypeUsageIndex>
{
    private readonly string[] _sources;
    private readonly string[] _destinations;

    private ForgeTypeUsageIndex(string[] sources, string[] destinations)
    {
        _sources = sources;
        _destinations = destinations;
    }

    public static ForgeTypeUsageIndex Create(ImmutableArray<ForgeTypeUsage> usages)
    {
        var sources = new SortedSet<string>(StringComparer.Ordinal);
        var destinations = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var usage in usages)
        {
            sources.UnionWith(usage.SourceKeys);
            // A type reached through a flattening path is read by generated code, so it counts as a source
            sources.UnionWith(usage.FlatteningReachableKeys);
            destinations.UnionWith(usage.DestinationKeys);
        }
        return new ForgeTypeUsageIndex(sources.ToArray(), destinations.ToArray());
    }

    public bool IsSource(string typeKey) => Array.BinarySearch(_sources, typeKey, StringComparer.Ordinal) >= 0;
    public bool IsDestination(string typeKey) => Array.BinarySearch(_destinations, typeKey, StringComparer.Ordinal) >= 0;

    public bool Equals(ForgeTypeUsageIndex? other)
        => other is not null && _sources.SequenceEqual(other._sources) && _destinations.SequenceEqual(other._destinations);

    public override bool Equals(object? obj) => Equals(obj as ForgeTypeUsageIndex);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = 17;
            foreach (var k in _sources) hash = hash * 31 + k.GetHashCode();
            hash = hash * 31 + 1;
            foreach (var k in _destinations) hash = hash * 31 + k.GetHashCode();
            return hash;
        }
    }
}

/// <summary>
/// A member carrying <c>[ForgeMap]</c> or <c>[ForgeIgnore]</c>, reduced to what the FKF527/FKF528 checks need
/// (no symbols, so unchanged attributes stay cached).
/// </summary>
internal sealed class AttributeTargetInfo : IEquatable<AttributeTargetInfo>
{
    public AttributeTargetInfo(string typeKey, string typeName, string memberName, int side, SyntaxTree? tree, TextSpan span)
    {
        TypeKey = typeKey;
        TypeName = typeName;
        MemberName = memberName;
        Side = side;
        Tree = tree;
        Span = span;
    }

    /// <summary>Key of the containing type (see <see cref="ForgeTypeUsage"/>).</summary>
    public string TypeKey { get; }
    public string TypeName { get; }
    public string MemberName { get; }
    /// <summary><c>[ForgeIgnore(Side = ...)]</c>: 0 Both, 1 Source, 2 Destination (0 for <c>[ForgeMap]</c>).</summary>
    public int Side { get; }
    public SyntaxTree? Tree { get; }
    public TextSpan Span { get; }

    public Location? Location => Tree != null ? Location.Create(Tree, Span) : null;

    public bool Equals(AttributeTargetInfo? other)
        => other is not null
           && TypeKey == other.TypeKey
           && TypeName == other.TypeName
           && MemberName == other.MemberName
           && Side == other.Side
           && ReferenceEquals(Tree, other.Tree)
           && Span.Equals(other.Span);

    public override bool Equals(object? obj) => Equals(obj as AttributeTargetInfo);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = 17;
            hash = hash * 31 + TypeKey.GetHashCode();
            hash = hash * 31 + MemberName.GetHashCode();
            hash = hash * 31 + Side;
            hash = hash * 31 + Span.GetHashCode();
            return hash;
        }
    }
}
