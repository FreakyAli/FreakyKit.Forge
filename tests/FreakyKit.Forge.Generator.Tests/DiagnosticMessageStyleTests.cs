using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FreakyKit.Forge.Diagnostics;
using Microsoft.CodeAnalysis;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

/// <summary>
/// Keeps every descriptor's message in the style RS1032 enforces: a single-sentence message has no
/// trailing period; a multi-sentence message ends with one.
/// </summary>
public class DiagnosticMessageStyleTests
{
    private static IEnumerable<DiagnosticDescriptor> AllDescriptors() =>
        typeof(ForgeDiagnostics)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(DiagnosticDescriptor))
            .Select(f => (DiagnosticDescriptor)f.GetValue(null)!);

    [Fact]
    public void SingleSentenceMessages_HaveNoTrailingPeriod()
    {
        var offenders = AllDescriptors()
            .Where(d =>
            {
                var message = d.MessageFormat.ToString().TrimEnd();
                var isMultiSentence = message.TrimEnd('.').Contains(". ");
                return !isMultiSentence && message.EndsWith(".");
            })
            .Select(d => d.Id)
            .ToList();

        Assert.True(offenders.Count == 0, "Single-sentence messages ending in a period: " + string.Join(", ", offenders));
    }

    [Fact]
    public void MultiSentenceMessages_EndWithPeriod()
    {
        var offenders = AllDescriptors()
            .Where(d =>
            {
                var message = d.MessageFormat.ToString().TrimEnd();
                var isMultiSentence = message.TrimEnd('.').Contains(". ");
                return isMultiSentence && !message.EndsWith(".");
            })
            .Select(d => d.Id)
            .ToList();

        Assert.True(offenders.Count == 0, "Multi-sentence messages without a trailing period: " + string.Join(", ", offenders));
    }

    [Fact]
    public void AllDescriptorsAreDiscovered()
    {
        Assert.Equal(110, AllDescriptors().Select(d => d.Id).Distinct().Count());
    }
}
