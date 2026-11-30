using System;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace FreakyKit.Forge.Generator.Models;

/// <summary>
/// Equatable stand-in for <see cref="Diagnostic"/> carried through the incremental pipeline.
/// <para>
/// <see cref="Diagnostic"/> is not a good pipeline value: its message arguments can hold symbols that
/// never compare equal across compilations, which defeats output caching. This type stores the
/// descriptor (static, compared by reference), the location, and the arguments pre-formatted as strings.
/// </para>
/// <para>
/// The location keeps the <see cref="SyntaxTree"/> reference (not just the file path) so the reported
/// diagnostic is a real source location — <c>#pragma warning disable</c> keeps working. Unchanged files
/// keep the same tree instance across edits, so equality still holds; a SyntaxTree does not root a
/// Compilation.
/// </para>
/// </summary>
internal sealed class DiagnosticInfo : IEquatable<DiagnosticInfo>
{
    private DiagnosticInfo(DiagnosticDescriptor descriptor, SyntaxTree? tree, TextSpan span, string[] messageArgs)
    {
        Descriptor = descriptor;
        Tree = tree;
        Span = span;
        MessageArgs = messageArgs;
    }

    public DiagnosticDescriptor Descriptor { get; }
    public SyntaxTree? Tree { get; }
    public TextSpan Span { get; }
    public string[] MessageArgs { get; }

    public string Id => Descriptor.Id;
    public DiagnosticSeverity Severity => Descriptor.DefaultSeverity;

    public static DiagnosticInfo Create(DiagnosticDescriptor descriptor, Location? location, params object?[]? messageArgs)
    {
        var args = messageArgs == null
            ? Array.Empty<string>()
            : messageArgs.Select(a => a is IFormattable f
                    ? f.ToString(null, CultureInfo.InvariantCulture)
                    : a?.ToString() ?? string.Empty)
                .ToArray();

        return location != null && location.IsInSource
            ? new DiagnosticInfo(descriptor, location.SourceTree, location.SourceSpan, args)
            : new DiagnosticInfo(descriptor, null, default, args);
    }

    public Diagnostic ToDiagnostic()
    {
        var location = Tree != null ? Location.Create(Tree, Span) : Location.None;
        return Diagnostic.Create(Descriptor, location, MessageArgs);
    }

    public bool Equals(DiagnosticInfo? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return ReferenceEquals(Descriptor, other.Descriptor)
            && ReferenceEquals(Tree, other.Tree)
            && Span.Equals(other.Span)
            && MessageArgs.SequenceEqual(other.MessageArgs);
    }

    public override bool Equals(object? obj) => Equals(obj as DiagnosticInfo);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = 17;
            hash = hash * 31 + Descriptor.Id.GetHashCode();
            hash = hash * 31 + Span.GetHashCode();
            foreach (var arg in MessageArgs)
                hash = hash * 31 + arg.GetHashCode();
            return hash;
        }
    }
}
