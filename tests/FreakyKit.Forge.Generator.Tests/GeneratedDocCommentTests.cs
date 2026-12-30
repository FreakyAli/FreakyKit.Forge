using System.Linq;
using FreakyKit.Forge.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

/// <summary>
/// Generated XML doc comments are well-formed and their crefs resolve, for generic types, generic methods,
/// arrays, nullable value types and nested (qualified) types. The generated file disables warnings, so the
/// check compiles it with documentation diagnostics on and that pragma removed.
/// </summary>
public sealed class GeneratedDocCommentTests : GeneratorTestBase
{
    private static readonly string[] DocCommentWarnings = { "CS1570", "CS1572", "CS1573", "CS1574", "CS1580", "CS1581", "CS1584", "CS1658", "CS1723" };

    private static void AssertDocCommentsValid(string source)
    {
        var result = RunGenerator(source);
        AssertNoErrors(result);

        var parseOptions = new CSharpParseOptions(documentationMode: DocumentationMode.Diagnose);
        var generatedTrees = result.RunResult.GeneratedTrees
            .Select(t => CSharpSyntaxTree.ParseText(t.GetText().ToString().Replace("#pragma warning disable", ""), parseOptions, path: "Generated.g.cs"))
            .ToArray();
        Assert.NotEmpty(generatedTrees);

        var compilation = CSharpCompilation.Create(
            "DocCheck",
            new[] { CSharpSyntaxTree.ParseText(source, parseOptions, path: "Source.cs") }.Concat(generatedTrees),
            result.OutputCompilation.References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var docProblems = compilation.GetDiagnostics()
            .Where(d => DocCommentWarnings.Contains(d.Id) && d.Location.SourceTree?.FilePath == "Generated.g.cs")
            .ToList();
        Assert.True(docProblems.Count == 0, string.Join("\n", docProblems));
    }

    [Fact]
    public void GenericTypesAndMethods()
    {
        AssertDocCommentsValid("""
            using System;
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Box<T> { public T? Value { get; set; } }
                public class Person { public string Name { get; set; } = ""; }
                public class PersonDto { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class F
                {
                    public static partial Box<TOut> Map<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> map);
                    public static partial PersonDto ToDto(Person source);
                    public static partial List<PersonDto> ToDtos(List<Person> source);
                    public static partial Dictionary<string, PersonDto> ToDtoMap(Dictionary<string, Person> source);
                }
            }
            """);
    }

    [Fact]
    public void ArraysNullablesAndNestedTypes()
    {
        AssertDocCommentsValid("""
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Outer { public class Inner { public int? Count { get; set; } } }
                public class InnerDto { public int? Count { get; set; } }
                public class Person { public string Name { get; set; } = ""; }
                public class PersonDto { public string Name { get; set; } = ""; }
                [Forge]
                public static partial class F
                {
                    public static partial InnerDto ToDto(Outer.Inner source);
                    public static partial PersonDto ToPerson(Person source);
                    public static partial PersonDto[] ToArray(Person[] source);
                }
            }
            """);
    }
}
