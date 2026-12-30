using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace FreakyKit.Forge.Generator.Tests;

/// <summary>
/// Snapshot tests for generated code.
/// Each test compares the full generated output against a golden .verified.cs file.
/// This catches any unintended changes to the generated code structure and format.
/// </summary>
public sealed class SnapshotTests : GeneratorTestBase
{
    private static readonly string SnapshotsDir = Path.Combine(
        Path.GetDirectoryName(typeof(SnapshotTests).Assembly.Location)!,
        "Snapshots");

    private static void AssertSnapshot(string generated, [System.Runtime.CompilerServices.CallerMemberName] string testName = "")
    {
        Directory.CreateDirectory(SnapshotsDir);

        var verifiedPath = Path.Combine(SnapshotsDir, $"{testName}.verified.cs");
        var receivedPath = Path.Combine(SnapshotsDir, $"{testName}.received.cs");

        // Write the received output
        File.WriteAllText(receivedPath, generated);

        // If .verified.cs doesn't exist, fail with instructions
        if (!File.Exists(verifiedPath))
        {
            throw new Xunit.Sdk.XunitException(
                $"Snapshot file missing: {verifiedPath}\n" +
                $"Received output written to: {receivedPath}\n" +
                $"Review the output and rename .received.cs to .verified.cs to approve.");
        }

        // Compare with normalized line endings
        var verified = File.ReadAllText(verifiedPath);
        var normalizedGenerated = NormalizeLineEndings(generated);
        var normalizedVerified = NormalizeLineEndings(verified);

        if (normalizedGenerated != normalizedVerified)
        {
            throw new Xunit.Sdk.XunitException(
                $"Snapshot mismatch for {testName}:\n" +
                $"Expected: {verifiedPath}\n" +
                $"Received: {receivedPath}\n" +
                $"Diff:\n{CreateDiff(normalizedVerified, normalizedGenerated)}");
        }

        // Clean up received file on success
        File.Delete(receivedPath);
    }

    private static string CreateDiff(string expected, string actual)
    {
        var expectedLines = expected.Split('\n');
        var actualLines = actual.Split('\n');
        var diff = new StringBuilder();
        var maxLines = Math.Max(expectedLines.Length, actualLines.Length);

        for (int i = 0; i < maxLines; i++)
        {
            var exp = i < expectedLines.Length ? expectedLines[i] : "<missing>";
            var act = i < actualLines.Length ? actualLines[i] : "<missing>";

            if (exp != act)
            {
                diff.AppendLine($"Line {i + 1}:");
                diff.AppendLine($"  Expected: {exp}");
                diff.AppendLine($"  Actual:   {act}");
            }
        }

        return diff.ToString();
    }

    private static string NormalizeLineEndings(string text)
    {
        return text.Replace("\r\n", "\n").Replace("\r", "\n");
    }

    [Fact]
    public void SimpleFlatMapping()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Person { public string Name { get; set; } = ""; }
                public class PersonDto { public string Name { get; set; } = ""; }

                [Forge]
                public static partial class PersonForges
                {
                    public static partial PersonDto ToDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        AssertSnapshot(generated);
    }

    [Fact]
    public void NestedMapping_AllowNestedForging()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Person { public string Name { get; set; } = ""; public Address Home { get; set; } = new(); }
                public class PersonDto { public string Name { get; set; } = ""; public AddressDto Home { get; set; } = new(); }

                [Forge]
                public static partial class PersonForges
                {
                    public static partial AddressDto ToAddressDto(Address source);

                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial PersonDto ToDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        AssertSnapshot(generated);
    }

    [Fact]
    public void ConstructorAndObjectInitializer()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Person
                {
                    public string Name { get; set; } = "";
                    public int Age { get; set; }
                }

                public class PersonDto
                {
                    public PersonDto(string name) { Name = name; }
                    public string Name { get; set; }
                    public int Age { get; set; }
                }

                [Forge]
                public static partial class PersonForges
                {
                    public static partial PersonDto ToDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        AssertSnapshot(generated);
    }

    [Fact]
    public void UpdateMethod_VoidReturn()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Person { public string Name { get; set; } = ""; }
                public class PersonDto { public string Name { get; set; } = ""; }

                [Forge]
                public static partial class PersonForges
                {
                    [ForgeMethod]
                    public static partial void UpdateDto(Person source, PersonDto dest);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        AssertSnapshot(generated);
    }

    [Fact]
    public void FlatteningWithPrefix()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class Person { public string Name { get; set; } = ""; public Address Home { get; set; } = new(); }

                public class PersonDto
                {
                    public string Name { get; set; } = "";
                    public string HomeCity { get; set; } = "";
                }

                [Forge]
                public static partial class PersonForges
                {
                    [ForgeMethod(AllowFlattening = true)]
                    public static partial PersonDto ToDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        AssertSnapshot(generated);
    }

    [Fact]
    public void InitOnlyProperties()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Person { public string Name { get; set; } = ""; }

                public class PersonDto
                {
                    public string Name { get; init; } = "";
                }

                [Forge]
                public static partial class PersonForges
                {
                    public static partial PersonDto ToDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        AssertSnapshot(generated);
    }

    [Fact]
    public void ExtensionMethods_DefaultBehavior()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Person { public string Name { get; set; } = ""; }
                public class PersonDto { public string Name { get; set; } = ""; }

                [Forge]
                public static partial class PersonForges
                {
                    public static partial PersonDto ToDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        Assert.Contains("public static class PersonForgesExtensions", generated);
        Assert.Contains("public static PersonDto ToDto(this Person source)", generated);
        Assert.Contains("return PersonForges.ToDto(source);", generated);
    }

    [Fact]
    public void ExtensionMethods_MultipleMethodsInClass()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Person { public string Name { get; set; } = ""; public int Age { get; set; } }
                public class PersonDto { public string Name { get; set; } = ""; public int Age { get; set; } }
                public class PersonSummary { public string Name { get; set; } = ""; }

                [Forge]
                public static partial class PersonForges
                {
                    public static partial PersonDto ToDto(Person source);
                    public static partial PersonSummary ToSummary(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        Assert.Contains("public static PersonDto ToDto(this Person source)", generated);
        Assert.Contains("public static PersonSummary ToSummary(this Person source)", generated);
        Assert.Equal(2, CountOccurrences(generated, "return PersonForges."));
    }

    [Fact]
    public void ExtensionMethods_UpdateMethod()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Person { public string Name { get; set; } = ""; }
                public class PersonDto { public string Name { get; set; } = ""; }

                [Forge]
                public static partial class PersonForges
                {
                    [ForgeMethod]
                    public static partial void UpdateDto(Person source, PersonDto dest);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        Assert.Contains("public static void UpdateDto(this Person source, PersonDto dest)", generated);
        Assert.Contains("PersonForges.UpdateDto(source, dest);", generated);
    }

    [Fact]
    public void ExtensionMethods_OptOut()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Person { public string Name { get; set; } = ""; }
                public class PersonDto { public string Name { get; set; } = ""; }

                [Forge(GenerateExtensionMethods = false)]
                public static partial class PersonForges
                {
                    public static partial PersonDto ToDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        Assert.Contains("public static partial PersonDto ToDto(Person source)", generated);
        Assert.DoesNotContain("this Person source", generated);
    }

    [Fact]
    public void EnumStringMapping_EnumToString()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public enum Status { Active, Inactive, Pending }
                public class Order { public Status Status { get; set; } }
                public class OrderDto { public string Status { get; set; } = ""; }

                [Forge]
                public static partial class OrderForges
                {
                    public static partial OrderDto ToDto(Order source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        Assert.Contains("__result.Status = source.Status.ToString()", generated);
        AssertSnapshot(generated);
    }

    [Fact]
    public void EnumStringMapping_StringToEnum()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public enum Status { Active, Inactive, Pending }
                public class OrderDto { public Status Status { get; set; } }
                public class Order { public string Status { get; set; } = ""; }

                [Forge]
                public static partial class OrderForges
                {
                    public static partial OrderDto ToDto(Order source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        Assert.Contains("System.Enum.Parse<Status>(source.Status)", generated);
        AssertSnapshot(generated);
    }

    [Fact]
    public void EnumStringMapping_StringSourceToEnumDest()
    {
        // Test enum-string mapping: string property maps to enum property
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public enum Status { Active = 0, Inactive = 1, Pending = 2 }
                public class Order { public string Status { get; set; } = "Active"; }
                public class OrderDto { public Status Status { get; set; } }

                [Forge]
                public static partial class OrderForges
                {
                    [ForgeMethod]
                    public static partial OrderDto ToDto(Order source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        // Should generate enum parsing code
        Assert.Contains("Status", generated);
        Assert.Contains("ToDto", generated);
        // Should handle string-to-enum conversion (likely using Enum.Parse or similar)
        Assert.Contains("__result.Status", generated);
    }

    [Fact]
    public void EnumMapping_SameEnumType_DirectAssignment()
    {
        // When both source and dest have the same enum type, direct assignment is used
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public enum Priority { Low = 1, Medium = 2, High = 3 }
                public class Task { public Priority Priority { get; set; } }
                public class TaskDto { public Priority Priority { get; set; } }

                [Forge]
                public static partial class TaskForges
                {
                    [ForgeMethod]
                    public static partial TaskDto ToDto(Task source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        // Should generate direct enum assignment
        Assert.Contains("__result.Priority = source.Priority", generated);
    }

    [Fact]
    public void EnumStringMapping_InheritedMember()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public enum Level { Low, Medium, High }
                public class Item { public string Level { get; set; } = "Low"; }
                public class ItemBase { public Level Level { get; set; } }
                public class ItemDto : ItemBase { }

                [Forge]
                public static partial class ItemForges
                {
                    public static partial ItemDto ToDto(Item source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        // Verify enum-string mapping works for inherited member (destSymbol is null case)
        Assert.Contains("System.Enum.Parse<Level>(source.Level)", generated);
    }

    [Fact]
    public void PolymorphicDispatch_SwitchExpression()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Animal { public string Name { get; set; } = ""; }
                public class Dog : Animal { public string Breed { get; set; } = ""; }
                public class Cat : Animal { public bool Indoor { get; set; } }

                public class AnimalDto { public string Name { get; set; } = ""; }
                public class DogDto : AnimalDto { public string Breed { get; set; } = ""; }
                public class CatDto : AnimalDto { public bool Indoor { get; set; } }

                [Forge]
                public static partial class AnimalForges
                {
                    public static partial DogDto MapDog(Dog source);
                    public static partial CatDto MapCat(Cat source);

                    [ForgePolymorphic(typeof(Dog), nameof(MapDog))]
                    [ForgePolymorphic(typeof(Cat), nameof(MapCat))]
                    public static partial AnimalDto MapAny(Animal source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);

        AssertSnapshot(generated);
    }

    [Fact]
    public void ForgeIncludes_BasePropertyInheritance()
    {
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class BaseEntity { public int Id { get; set; } public string CreatedAt { get; set; } }
                public class BaseDto { public int Id { get; set; } public string CreatedAt { get; set; } }

                public class Person : BaseEntity { public string Name { get; set; } }
                public class PersonDto : BaseDto { public string Name { get; set; } }

                [Forge]
                public static partial class BaseForges
                {
                    public static partial BaseDto ToBaseDto(BaseEntity source);
                }

                [Forge]
                [ForgeIncludes(typeof(BaseForges))]
                public static partial class PersonForges
                {
                    public static partial PersonDto ToDto(Person source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);

        // Get PersonForges output by generator hint name in file path
        var personOutput = result.RunResult.GeneratedTrees
            .Where(t => t.FilePath.EndsWith("TestNs_PersonForges.Forge.g.cs"))
            .Select(t => t.GetText().ToString())
            .FirstOrDefault();
        Assert.NotNull(personOutput);

        AssertSnapshot(personOutput);
    }

    [Fact]
    public void InheritedForgeMapOptions()
    {
        // [ForgeMap] options declared on base types of the source and destination, and a condition
        // method whose parameter is the source's base type.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class SourceBase
                {
                    [ForgeMap("Name", IgnoreIfNull = ForgePolicy.True)]
                    public string? Name { get; set; }
                    [ForgeMap("Age", DefaultValue = 0)]
                    public int? Age { get; set; }
                }
                public class Source : SourceBase { public int Score { get; set; } }

                public class DestBase
                {
                    [ForgeMap("Score", Condition = "HasScore")]
                    public int Score { get; set; }
                }
                public class Dest : DestBase
                {
                    public string Name { get; set; } = "";
                    public int Age { get; set; }
                }

                [Forge]
                public static partial class MyForges
                {
                    public static partial Dest ToDest(Source source);

                    public static bool HasScore(SourceBase source) => source.Age != null;
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        AssertSnapshot(generated);
    }

    [Fact]
    public void SharedMemberDecisions()
    {
        // A profile assigns Home through its nested forge method, which the consuming class can't call itself; the
        // consuming class also skips a collection whose elements need its own (disabled) nested forge method, and a
        // destination property with a private setter.
        const string source = """
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class Order { public int Id { get; set; } }
                public class OrderDto { public int Id { get; set; } }
                public class SrcBase { public Address Home { get; set; } = new(); }
                public class Src : SrcBase
                {
                    public int Id { get; set; }
                    public string Status { get; set; } = "";
                    public List<Order> Orders { get; set; } = new();
                }
                public class DstBase { public AddressDto Home { get; set; } = new(); }
                public class Dst : DstBase
                {
                    public int Id { get; set; }
                    public string Status { get; private set; } = "";
                    public List<OrderDto> Orders { get; set; } = new();
                }

                [Forge]
                public static partial class BaseForges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial DstBase ToBase(SrcBase source);
                    public static partial AddressDto ToAddress(Address source);
                }

                [Forge, ForgeIncludes(typeof(BaseForges))]
                public static partial class MyForges
                {
                    public static partial OrderDto ToOrder(Order source);
                    public static partial Dst ToDst(Src source);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = result.RunResult.GeneratedTrees
            .Select(t => t.GetText().ToString())
            .Single(t => t.Contains("partial class MyForges"));
        AssertSnapshot(generated);
    }

    [Fact]
    public void HandWrittenImplementation()
    {
        // Hand-written forge-shaped methods (ToAddress, Map(B)) and a hand-written hook: only To and Map(A) are
        // generated, To calls the hand-written ToAddress, and no forwarders are emitted for the hand-written ones.
        const string source = """
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Address { public string City { get; set; } = ""; }
                public class AddressDto { public string City { get; set; } = ""; }
                public class A { public string Name { get; set; } = ""; }
                public class B { public string Name { get; set; } = ""; }
                public class Src { public string Name { get; set; } = ""; public Address Home { get; set; } = new(); }
                public class Dst { public string Name { get; set; } = ""; public AddressDto Home { get; set; } = new(); }

                [Forge]
                public static partial class MyForges
                {
                    [ForgeMethod(AllowNestedForging = true)]
                    public static partial Dst To(Src source);

                    public static partial AddressDto ToAddress(Address source);
                    public static partial AddressDto ToAddress(Address source) => new AddressDto { City = source.City.Trim() };

                    public static partial Dst Map(A source);
                    public static partial Dst Map(B source);
                    public static partial Dst Map(B source) => new Dst { Name = source.Name };

                    static partial void OnAfterTo(Src source, Dst result);
                    static partial void OnAfterTo(Src source, Dst result) => result.Name = result.Name.Trim();
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        AssertSnapshot(generated);
    }

    [Fact]
    public void GenericForgeMethods()
    {
        // Generic forge methods: a wrapper (own members copied, payload member / list / dictionary through the
        // mapper), a record bound through its constructor, a collection projection, constraints repeated on the
        // implementation and the extension forwarder, and a generic after-hook.
        const string source = """
            using System;
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class ApiResponse<T>
                {
                    public int Status { get; set; }
                    public T? Data { get; set; }
                    public List<T> Items { get; set; } = new();
                    public Dictionary<string, T> ByKey { get; set; } = new();
                }
                public record Result<T>(bool Ok, T Value);

                [Forge]
                public static partial class Wrappers
                {
                    public static partial ApiResponse<TOut> ToResponse<TIn, TOut>(ApiResponse<TIn> source, Func<TIn, TOut> map)
                        where TOut : class;
                    static partial void OnAfterToResponse<TIn, TOut>(ApiResponse<TIn> source, ApiResponse<TOut> result) where TOut : class;

                    public static partial Result<TOut> ToResult<TIn, TOut>(Result<TIn> source, Func<TIn, TOut> map);

                    public static partial List<TOut> MapAll<TIn, TOut>(List<TIn> source, Func<TIn, TOut> map);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = AssertSingleGeneratedFile(result);
        AssertSnapshot(generated);
    }

    [Fact]
    public void GenericUpdateAndProfiles()
    {
        // A generic update method, and a consumer inheriting from a generic [ForgeIncludes] profile: the profile's
        // fields are mapped through its mapper, which the inherited assignments call as the consumer's mapper.
        const string source = """
            using System;
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Box<T> { public int Version { get; set; } public T? Value { get; set; } }
                public class Page<T> { public T First = default!; public List<T> Rows = new(); }
                public class PageDto<T> { public T First = default!; public List<T> Rows = new(); }
                public class SearchPage<T> : Page<T> { public string Query { get; set; } = ""; }
                public class SearchPageDto<T> : PageDto<T> { public string Query { get; set; } = ""; }

                [Forge]
                public static partial class Profiles
                {
                    [ForgeMethod(ShouldIncludeFields = true)]
                    public static partial PageDto<TOut> ToPage<TIn, TOut>(Page<TIn> source, Func<TIn, TOut> map);
                }

                [Forge, ForgeIncludes(typeof(Profiles))]
                public static partial class Mappers
                {
                    public static partial void Apply<TIn, TOut>(Box<TIn> source, Box<TOut> dest, Func<TIn, TOut> map);
                    public static partial SearchPageDto<B> ToSearch<A, B>(SearchPage<A> page, Func<A, B> convert);
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        var generated = result.RunResult.GeneratedTrees
            .Select(t => t.GetText().ToString())
            .Single(t => t.Contains("class Mappers"));
        AssertSnapshot(generated);
    }

    [Fact]
    public void GenericEdgeCases()
    {
        // Keyword identifiers (escaped), a mapper named like the element temporary, a forwarder whose type argument
        // only the return type mentions, a nullable value-type mapper input, a generic hook with other type parameter
        // names, and a condition whose overloads need the argument cast.
        const string source = """
            using System;
            using System.Collections.Generic;
            using FreakyKit.Forge;
            namespace TestNs
            {
                public class Box<T> { public int Id { get; set; } public T Value { get; set; } = default!; public List<T> All { get; set; } = new(); }
                public class Tag<T> { public int Id { get; set; } }
                public class In<T> where T : struct { public T? Value { get; set; } }
                public class Out<T> { public T Value { get; set; } = default!; }
                public class SrcBase { public int Score { get; set; } }
                public class Src : SrcBase { }
                public class Dst { [ForgeMap("Score", Condition = "Keep")] public int Score { get; set; } }

                [Forge]
                public static partial class Mappers
                {
                    public static partial Box<@out> Map<@in, @out>(Box<@in> @event, Func<@in, @out> @class) where @in : class;
                    public static partial Box<TOut> MapX<TIn, TOut>(Box<TIn> source, Func<TIn, TOut> x);
                    public static partial Tag<TOut> Relabel<TIn, TOut>(Tag<TIn> source);
                    public static partial Out<TOut> FromNullable<TIn, TOut>(In<TIn> source, Func<TIn?, TOut> map) where TIn : struct;
                    public static partial Dst ToDst(Src source);

                    static partial void OnAfterMapX<B, A>(Box<A> source, Box<B> result);

                    internal static bool Keep(SrcBase source) => source.Score > 0;
                    internal static int Keep(Src source) => source.Score;
                }
            }
            """;

        var result = RunGenerator(source);
        AssertNoErrors(result);
        AssertSnapshot(AssertSingleGeneratedFile(result));
    }

    private static int CountOccurrences(string text, string substring)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(substring, index)) != -1)
        {
            count++;
            index += substring.Length;
        }
        return count;
    }
}
