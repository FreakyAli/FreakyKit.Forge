using Xunit;

namespace FreakyKit.Forge.Analyzers.Tests;

public sealed class PolymorphicAnalyzerTests : AnalyzerTestBase
{
    [Fact]
    public void FKF800_MethodNotFound_EmitsError()
    {
        const string source = """
            using FreakyKit.Forge;

            namespace TestNs
            {
                public class Animal { public string Name { get; set; } }
                public class Dog : Animal { }
                public class AnimalDto { public string Name { get; set; } }

                [Forge]
                public static partial class Forges
                {
                    [ForgePolymorphic(typeof(Dog), "NonExistent")]
                    public static partial AnimalDto MapAny(Animal source);
                }
            }
            """;

        AssertToolchainContainsDiagnostic(source, "FKF800");
    }

    [Fact]
    public void FKF801_ReturnTypeMismatch_EmitsError()
    {
        const string source = """
            using FreakyKit.Forge;

            namespace TestNs
            {
                public class Animal { public string Name { get; set; } }
                public class Dog : Animal { }
                public class AnimalDto { public string Name { get; set; } }
                public class UnrelatedDto { public string Name { get; set; } }

                [Forge]
                public static partial class Forges
                {
                    public static partial UnrelatedDto MapDog(Dog source);

                    [ForgePolymorphic(typeof(Dog), nameof(MapDog))]
                    public static partial AnimalDto MapAny(Animal source);
                }
            }
            """;

        AssertToolchainContainsDiagnostic(source, "FKF801");
    }

    [Fact]
    public void FKF802_SourceTypeMismatch_EmitsError()
    {
        const string source = """
            using FreakyKit.Forge;

            namespace TestNs
            {
                public class Animal { public string Name { get; set; } }
                public class Unrelated { public string Name { get; set; } }
                public class AnimalDto { public string Name { get; set; } }

                [Forge]
                public static partial class Forges
                {
                    public static partial AnimalDto MapUnrelated(Unrelated source);

                    [ForgePolymorphic(typeof(Unrelated), nameof(MapUnrelated))]
                    public static partial AnimalDto MapAny(Animal source);
                }
            }
            """;

        AssertToolchainContainsDiagnostic(source, "FKF802");
    }

    [Fact]
    public void FKF803_UnreachablePattern_EmitsError()
    {
        const string source = """
            using FreakyKit.Forge;

            namespace TestNs
            {
                public class Animal { public string Name { get; set; } }
                public class Dog : Animal { }
                public class AnimalDto { public string Name { get; set; } }
                public class DogDto : AnimalDto { }

                [Forge]
                public static partial class Forges
                {
                    public static partial AnimalDto MapBase(Animal source);
                    public static partial DogDto MapDog(Dog source);

                    [ForgePolymorphic(typeof(Animal), nameof(MapBase))]
                    [ForgePolymorphic(typeof(Dog), nameof(MapDog))]
                    public static partial AnimalDto MapAny(Animal source);
                }
            }
            """;

        AssertToolchainContainsDiagnostic(source, "FKF803");
    }

    [Fact]
    public void FKF804_IncompatibleOptions_EmitsError()
    {
        const string source = """
            using FreakyKit.Forge;

            namespace TestNs
            {
                public class Animal { public string Name { get; set; } }
                public class Dog : Animal { }
                public class AnimalDto { public string Name { get; set; } }
                public class DogDto : AnimalDto { }

                [Forge]
                public static partial class Forges
                {
                    public static partial DogDto MapDog(Dog source);

                    [ForgeMethod(AllowFlattening = true)]
                    [ForgePolymorphic(typeof(Dog), nameof(MapDog))]
                    public static partial AnimalDto MapAny(Animal source);
                }
            }
            """;

        AssertToolchainContainsDiagnostic(source, "FKF804");
    }

    [Fact]
    public void FKF805_ExpressionNotSupported_EmitsError()
    {
        const string source = """
            using FreakyKit.Forge;

            namespace TestNs
            {
                public class Animal { public string Name { get; set; } }
                public class Dog : Animal { }
                public class AnimalDto { public string Name { get; set; } }
                public class DogDto : AnimalDto { }

                [Forge]
                public static partial class Forges
                {
                    public static partial DogDto MapDog(Dog source);

                    [ForgeMethod(GenerateExpression = true)]
                    [ForgePolymorphic(typeof(Dog), nameof(MapDog))]
                    public static partial AnimalDto MapAny(Animal source);
                }
            }
            """;

        AssertToolchainContainsDiagnostic(source, "FKF805");
    }

    [Fact]
    public void FKF806_DuplicateSourceType_EmitsError()
    {
        const string source = """
            using FreakyKit.Forge;

            namespace TestNs
            {
                public class Animal { public string Name { get; set; } }
                public class Dog : Animal { }
                public class AnimalDto { public string Name { get; set; } }
                public class DogDto : AnimalDto { }

                [Forge]
                public static partial class Forges
                {
                    public static partial DogDto MapDog(Dog source);
                    public static partial DogDto MapDog2(Dog source);

                    [ForgePolymorphic(typeof(Dog), nameof(MapDog))]
                    [ForgePolymorphic(typeof(Dog), nameof(MapDog2))]
                    public static partial AnimalDto MapAny(Animal source);
                }
            }
            """;

        AssertToolchainContainsDiagnostic(source, "FKF806");
    }

    [Fact]
    public void FKF800_TargetMethodParamTypeMismatch_FindsMethodByName()
    {
        const string source = """
            using FreakyKit.Forge;

            namespace TestNs
            {
                public class Animal { public string Name { get; set; } }
                public class Dog : Animal { }
                public class Cat : Animal { }
                public class AnimalDto { public string Name { get; set; } }
                public class CatDto : AnimalDto { }

                [Forge]
                public static partial class Forges
                {
                    public static partial CatDto MapCat(Cat source);

                    [ForgePolymorphic(typeof(Dog), nameof(MapCat))]
                    public static partial AnimalDto MapAny(Animal source);
                }
            }
            """;

        // MapCat accepts Cat, not Dog — but since we match by name only and
        // the method has 1 param, it matches. The actual parameter type
        // compatibility is enforced at the C# compilation level.
        // This test verifies the method IS found (no FKF800).
        AssertToolchainNotContainsDiagnostic(source, "FKF800");
    }

    [Fact]
    public void ValidPolymorphicMethod_NoDiagnosticErrors()
    {
        const string source = """
            using FreakyKit.Forge;

            namespace TestNs
            {
                public class Animal { public string Name { get; set; } }
                public class Dog : Animal { public string Breed { get; set; } }
                public class Cat : Animal { public bool Indoor { get; set; } }

                public class AnimalDto { public string Name { get; set; } }
                public class DogDto : AnimalDto { public string Breed { get; set; } }
                public class CatDto : AnimalDto { public bool Indoor { get; set; } }

                [Forge]
                public static partial class Forges
                {
                    public static partial DogDto MapDog(Dog source);
                    public static partial CatDto MapCat(Cat source);

                    [ForgePolymorphic(typeof(Dog), nameof(MapDog))]
                    [ForgePolymorphic(typeof(Cat), nameof(MapCat))]
                    public static partial AnimalDto MapAny(Animal source);
                }
            }
            """;

        AssertToolchainNotContainsDiagnostic(source, "FKF800");
        AssertToolchainNotContainsDiagnostic(source, "FKF801");
        AssertToolchainNotContainsDiagnostic(source, "FKF802");
        AssertToolchainNotContainsDiagnostic(source, "FKF803");
        AssertToolchainNotContainsDiagnostic(source, "FKF804");
        AssertToolchainNotContainsDiagnostic(source, "FKF805");
        AssertToolchainNotContainsDiagnostic(source, "FKF806");
    }
}
