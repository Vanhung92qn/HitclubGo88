using System.Reflection;

namespace Games.BanCa.Tests;

/// <summary>
/// Money's randomness and the world's are kept apart (CLAUDE.md rule 15; docs/THIET-KE-BAN-CA.md §2.2): the seeded world
/// generator is predictable by design, so no catch rule may ever take it, and the world never takes a money source.
/// </summary>
public sealed class RandomnessSeparationTests
{
    [Fact]
    public void The_world_generator_is_no_money_source()
    {
        Assert.False(typeof(IRandomSource).IsAssignableFrom(typeof(WorldRandom)));
    }

    [Fact]
    public void No_catch_rule_takes_the_world_generator()
    {
        var catchTypes = new[] { typeof(CatchOdds), typeof(CatchOutcome), typeof(BulletBook) };
        var parameters = catchTypes
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .SelectMany(method => method.GetParameters())
            .ToList();

        // A check that looked at nothing would pass: CatchOdds.Decide takes the money source.
        Assert.Contains(parameters, parameter => parameter.ParameterType == typeof(IRandomSource));
        Assert.DoesNotContain(parameters, parameter => parameter.ParameterType == typeof(WorldRandom));
    }

    [Fact]
    public void The_world_takes_no_money_source()
    {
        var members = typeof(FishSchedule).GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance);
        var types = members.OfType<MethodBase>().SelectMany(method => method.GetParameters()).Select(parameter => parameter.ParameterType)
            .Concat(members.OfType<FieldInfo>().Select(field => field.FieldType))
            .ToList();

        Assert.Contains(typeof(WorldRandom), types);
        Assert.DoesNotContain(typeof(IRandomSource), types);
    }
}
