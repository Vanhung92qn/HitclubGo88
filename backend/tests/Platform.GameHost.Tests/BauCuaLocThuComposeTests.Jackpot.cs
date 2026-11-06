using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.GameHost.Tests;

/// <summary>
/// Production's compose runs the model-A jackpots (docs/THIET-KE-HU.md — LAB ONLY): the switches of Bầu Cua's games 16 and 12,
/// of Tứ Linh's 14, of Roulette's 427, of Sun Rồng's 501, of Aviator's 506, of Kỳ Lân's 508 (since 10bd17d) and of Rồng Hổ's 507 on — Keno's 415 off until the owner tries it —, and sign-up closed — without which every jackpot is off — as
/// the game hosts, the api and the worker read them (<see cref="JackpotSwitch.On"/>).
/// </summary>
public sealed partial class BauCuaLocThuComposeTests
{
    [Fact]
    public void Productions_compose_runs_the_jackpots_of_games_16_12_14_427_501_506_507_and_508_with_sign_up_closed()
    {
        var settings = new Dictionary<string, string?>();
        foreach (var line in File.ReadAllLines(Path.Combine(RepositoryRoot(), "deploy", "compose.yml")))
        {
            if (JackpotSetting().Match(line) is { Success: true } match)
            {
                settings[match.Groups["key"].Value.Replace("__", ":", StringComparison.Ordinal)] = match.Groups["value"].Value;
            }
        }

        Assert.Equal([12, 14, 16, 427, 501, 506, 507, 508], JackpotSwitch.On(new ConfigurationBuilder().AddInMemoryCollection(settings).Build()));
    }

    [GeneratedRegex("""^\s+(?<key>Jackpot__\w+|Identity__RegistrationOpen):\s+"(?<value>[^"$]*)"\s*$""")]
    private static partial Regex JackpotSetting();
}
