using Xunit;

namespace FreakyKit.Forge.Integration.Tests.Runtime;

/// <summary>
/// [ForgeMap] options on members declared on a base type of the source or destination take effect at
/// runtime, including a condition method whose parameter is a base type of the source, and a condition
/// method that lives on an included [ForgeIncludes] profile class.
/// </summary>
public sealed class InheritedMemberRuntimeTests : RuntimeScenarioTestBase
{
    [Fact]
    public void IgnoreIfNull_OnInheritedMembers_KeepsExistingValues()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class PatchBase { [ForgeMap("Name", IgnoreIfNull = ForgePolicy.True)] public string? Name { get; set; } }
                public class Patch : PatchBase { public string? Email { get; set; } public string? Nick { get; set; } }
                public class UserBase { [ForgeMap("Nick", IgnoreIfNull = ForgePolicy.True)] public string Nick { get; set; } = ""; }
                public class User : UserBase { public string Name { get; set; } = ""; public string? Email { get; set; } }

                [Forge]
                public static partial class F
                {
                    public static partial void Apply(Patch source, User dest);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var user = new User { Name = "Ann", Email = "a@x", Nick = "annie" };
                        F.Apply(new Patch { Name = null, Email = null, Nick = null }, user);
                        var kept = $"{user.Name}|{user.Email ?? "null"}|{user.Nick}";
                        F.Apply(new Patch { Name = "Bob", Email = "b@x", Nick = "bobby" }, user);
                        return $"{kept}/{user.Name}|{user.Email}|{user.Nick}";
                    }
                }
            }
            """);
        // Name/Nick (inherited, IgnoreIfNull) keep their values on null; Email (no option) is overwritten.
        Assert.Equal("Ann|null|annie/Bob|b@x|bobby", result);
    }

    [Fact]
    public void Condition_OnInheritedDestMember_WithBaseTypeParameter()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class EntityBase { public bool Approved { get; set; } }
                public class Order : EntityBase { public int Total { get; set; } }
                public class DtoBase { [ForgeMap("Total", Condition = "IsApproved")] public int Total { get; set; } = -1; }
                public class OrderDto : DtoBase { }

                [Forge]
                public static partial class F
                {
                    public static partial OrderDto To(Order source);
                    public static bool IsApproved(EntityBase source) => source.Approved;
                }

                public static class Scenario
                {
                    public static string Run() =>
                        $"{F.To(new Order { Total = 5, Approved = true }).Total}|{F.To(new Order { Total = 5, Approved = false }).Total}";
                }
            }
            """);
        Assert.Equal("5|-1", result);
    }

    [Fact]
    public void Condition_FromIncludedProfile_AppliesToDerivedForge()
    {
        var result = RunScenario("""
            using FreakyKit.Forge;
            namespace S
            {
                public class BaseEntity { public int Id { get; set; } public string? Status { get; set; } }
                public class BaseDto
                {
                    public int Id { get; set; }
                    [ForgeMap("Status", Condition = "HasStatus")]
                    public string? Status { get; set; } = "unset";
                }
                public class Person : BaseEntity { public string Name { get; set; } = ""; }
                public class PersonDto : BaseDto { public string Name { get; set; } = ""; }

                [Forge]
                public static partial class BaseForges
                {
                    public static partial BaseDto ToBaseDto(BaseEntity source);
                    public static bool HasStatus(BaseEntity source) => source.Status != null;
                }

                [Forge]
                [ForgeIncludes(typeof(BaseForges))]
                public static partial class PersonForges
                {
                    public static partial PersonDto ToDto(Person source);
                }

                public static class Scenario
                {
                    public static string Run()
                    {
                        var withStatus = PersonForges.ToDto(new Person { Id = 1, Name = "Ann", Status = "active" });
                        var without = PersonForges.ToDto(new Person { Id = 2, Name = "Bob", Status = null });
                        return $"{withStatus.Status}|{without.Status}";
                    }
                }
            }
            """);
        Assert.Equal("active|unset", result);
    }
}
