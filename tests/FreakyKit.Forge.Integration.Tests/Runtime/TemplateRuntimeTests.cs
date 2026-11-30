using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// The `dotnet new forge-mapper` template (src/FreakyKit.Forge.Templates) must produce code that builds
/// and maps correctly for every option combination. This renders the template file the way the template
/// engine would (the symbols from .template.config/template.json, including derived ones, plus #if option
/// blocks) and runs it.
/// </summary>
public sealed class TemplateRuntimeTests : RuntimeScenarioTestBase
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    public void ForgeMapperTemplate_BuildsAndMaps(bool update, bool expression, bool collection)
    {
        var options = new Dictionary<string, bool> { ["update"] = update, ["expression"] = expression, ["collection"] = collection };
        var mapper = Substitute(Render(File.ReadAllText(TemplateFile("MapperForges.cs")), options), new Dictionary<string, string>
        {
            ["namespace"] = "Shop",
            ["name"] = "Person",
            ["source"] = "Person",
            ["destination"] = "PersonDto",
        });

        var checks = new List<string> { "PersonForges.ToPersonDto(p).Name" };
        if (update) checks.Add("Updated(p)");
        if (expression) checks.Add("PersonForges.ToPersonDtoExpression.Compile()(p).Name");
        if (collection) checks.Add("PersonForges.ToPersonDtoList(new() { p })[0].Name");

        // The template uses a file-scoped namespace, so the test types simply join it.
        var result = RunScenario(mapper + $$"""

            public class Person    { public string Name { get; set; } = ""; }
            public class PersonDto { public string Name { get; set; } = ""; }

            public static class Scenario
            {
                {{(update ? "static string Updated(Person p) { var d = new PersonDto(); PersonForges.UpdatePersonDto(p, d); return d.Name; }" : "")}}
                public static string Run()
                {
                    var p = new Person { Name = "Ok" };
                    return string.Join(",", new[] { {{string.Join(", ", checks)}} });
                }
            }
            """);

        Assert.Equal(string.Join(",", Enumerable.Repeat("Ok", checks.Count)), result);
    }

    /// <summary>
    /// `dotnet new forge-mapper --source Models.Person --destination Contracts.PersonDto`: the qualified
    /// names stay in type positions, while method names use only the last segment (ToPersonDto, not
    /// ToContracts.PersonDto). The scenario is a single file with a file-scoped namespace, so the
    /// qualifiers are nested classes here; real namespaces resolve the same way.
    /// </summary>
    [Fact]
    public void ForgeMapperTemplate_QualifiedTypeNames_UseLastSegmentForMethodNames()
    {
        var options = new Dictionary<string, bool> { ["update"] = true, ["expression"] = true, ["collection"] = true };
        var mapper = Substitute(Render(File.ReadAllText(TemplateFile("MapperForges.cs")), options), new Dictionary<string, string>
        {
            ["namespace"] = "Shop",
            ["name"] = "Person",
            ["source"] = "Models.Person",
            ["destination"] = "Contracts.PersonDto",
        });

        Assert.Contains("public static partial Contracts.PersonDto ToPersonDto(Models.Person source);", mapper);
        Assert.Contains("public static partial void UpdatePersonDto(Models.Person source, Contracts.PersonDto destination);", mapper);
        Assert.Contains("public static partial List<Contracts.PersonDto> ToPersonDtoList(List<Models.Person> source);", mapper);

        var result = RunScenario(mapper + """

            public static class Models    { public class Person    { public string Name { get; set; } = ""; } }
            public static class Contracts { public class PersonDto { public string Name { get; set; } = ""; } }

            public static class Scenario
            {
                public static string Run()
                {
                    var p = new Models.Person { Name = "Ok" };
                    var d = new Contracts.PersonDto();
                    PersonForges.UpdatePersonDto(p, d);
                    return string.Join(",", new[]
                    {
                        PersonForges.ToPersonDto(p).Name,
                        d.Name,
                        PersonForges.ToPersonDtoExpression.Compile()(p).Name,
                        PersonForges.ToPersonDtoList(new() { p })[0].Name,
                    });
                }
            }
            """);

        Assert.Equal("Ok,Ok,Ok,Ok", result);
    }

    /// <summary>
    /// Replaces the template's tokens using the symbols in template.json: parameter and bind symbols take
    /// the given value (keyed by symbol name), derived symbols apply their <c>replace</c> (regex) form to
    /// their source symbol's value, and <c>sourceName</c> takes <c>values["name"]</c>.
    /// </summary>
    private static string Substitute(string text, IReadOnlyDictionary<string, string> values)
    {
        using var config = JsonDocument.Parse(File.ReadAllText(TemplateFile(".template.config", "template.json")));
        var root = config.RootElement;

        var replacements = new List<(string Token, string Value)>
        {
            (root.GetProperty("sourceName").GetString()!, values["name"]),
        };
        foreach (var symbol in root.GetProperty("symbols").EnumerateObject())
        {
            if (!symbol.Value.TryGetProperty("replaces", out var token))
                continue;

            var value = symbol.Value.GetProperty("type").GetString() == "derived"
                ? ApplyForm(
                    root.GetProperty("forms").GetProperty(symbol.Value.GetProperty("valueTransform").GetString()!),
                    values[symbol.Value.GetProperty("valueSource").GetString()!])
                : values[symbol.Name];
            replacements.Add((token.GetString()!, value));
        }

        // The engine matches every token in a single pass; replacing longest tokens first is equivalent
        // as long as no substituted value contains a token, which holds for the values used here.
        foreach (var (token, value) in replacements.OrderByDescending(r => r.Token.Length))
            text = text.Replace(token, value);
        return text;
    }

    private static string ApplyForm(JsonElement form, string value)
    {
        Assert.Equal("replace", form.GetProperty("identifier").GetString());
        return Regex.Replace(value, form.GetProperty("pattern").GetString()!, form.GetProperty("replacement").GetString()!);
    }

    /// <summary>Applies the template engine's <c>#if (option)</c> / <c>#else</c> / <c>#endif</c> blocks.</summary>
    private static string Render(string text, IReadOnlyDictionary<string, bool> options)
    {
        var output = new List<string>();
        var stack = new Stack<(bool Parent, bool Condition, bool InElse)>();
        bool Active() => stack.All(f => f.Parent && (f.InElse ? !f.Condition : f.Condition));

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var trimmed = line.Trim();
            if (trimmed.StartsWith("#if ("))
            {
                var name = trimmed.Substring(5, trimmed.IndexOf(')') - 5);
                stack.Push((Active(), options[name], false));
            }
            else if (trimmed == "#else")
            {
                var top = stack.Pop();
                stack.Push((top.Parent, top.Condition, true));
            }
            else if (trimmed == "#endif")
            {
                stack.Pop();
            }
            else if (Active())
            {
                output.Add(line);
            }
        }
        return string.Join("\n", output);
    }

    private static string TemplateFile(params string[] pathInTemplate)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FreakyKit.Forge.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(new[] { dir!.FullName, "src", "FreakyKit.Forge.Templates", "content", "forge-mapper" }.Concat(pathInTemplate).ToArray());
    }
}
