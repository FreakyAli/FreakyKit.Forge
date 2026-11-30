using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// The `dotnet new forge-mapper` template (src/FreakyKit.Forge.Templates) must produce code that builds
/// and maps correctly for every option combination. This renders the template file the way the template
/// engine would (token replacement + #if option blocks) and runs it.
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
        var mapper = Render(File.ReadAllText(TemplateFile()), options)
            .Replace("TemplateNamespace", "Shop")
            .Replace("TemplateSource", "Person")
            .Replace("TemplateDestination", "PersonDto")
            .Replace("MapperForges", "PersonForges");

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

    private static string TemplateFile()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FreakyKit.Forge.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "src", "FreakyKit.Forge.Templates", "content", "forge-mapper", "MapperForges.cs");
    }
}
