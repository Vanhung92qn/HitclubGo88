using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// A game's rules are pure (CLAUDE.md section 8): no I/O, no clock, no randomness of their own — everything is injected,
/// so tens of thousands of rounds run offline and a result can never come from a generator money must not use (rule 15:
/// <c>RandomNumberGenerator</c> only). The project rule (<see cref="DependencyRulesTests"/>) keeps packages out; this keeps
/// the base library's clocks, files and <c>System.Random</c> out of the source.
/// </summary>
public sealed partial class GameRulesPurityTests
{
    [Fact]
    public void Game_rules_use_no_clock_no_io_and_no_randomness_of_their_own()
    {
        var files = Directory
            .EnumerateDirectories(Path.Combine(RepositoryLayout.BackendRoot, "src"), "Games.*")
            .SelectMany(project => Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();

        // Guard against a check that "passes" because it looked at nothing.
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.TaiXiu/RoundRules.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.TienLen/Round.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.Sicbo/RoundRules.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.XocDia/RoundRules.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.SamLoc/Round.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.MauBinh/Round.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.Lieng/Round.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.Phom/Round.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.LoDe/Settlement.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.Baccarat/RoundRules.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.Roulette/Live/RouletteLiveRules.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.Poker/Round.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.XiTo/Round.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.Slots/SlotMachine.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.TrenDuoi/SessionRules.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.Aviator/RoundRules.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.Keno/TwentyOfEighty/TwentyOfEightyRules.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.XiDach/Settlement.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.BanCa/CatchOdds.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.Volta/VoltaResult.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.Catte/Round.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.BatMon/RoundRules.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.CaoRua/Round.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.TamHoa/RoundRules.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.NumberGame/NumberGameRules.cs");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "backend/src/Games.RussianRoulette/RoundRules.cs");

        var offenders = new List<string>();
        foreach (var file in files)
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (Forbidden().Match(lines[i]) is { Success: true } found)
                {
                    offenders.Add($"{RepositoryLayout.Relative(file)}:{i + 1}: {found.Value}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Game rules must take clocks, I/O and randomness from outside:\n" + string.Join('\n', offenders));
    }

    // Randomness: System.Random in any form. Clocks: the system's, and the injectable one (a rule takes its times as
    // arguments). I/O: files, consoles, the network.
    [GeneratedRegex(
        @"\bnew\s+Random\s*\(|\bRandom\s*\.\s*Shared\b|\bSystem\s*\.\s*Random\b(?!NumberGenerator)"
        + @"|\bDateTime(Offset)?\s*\.\s*(Now|UtcNow|Today)\b|\bEnvironment\s*\.\s*TickCount|\bStopwatch\b|\bTimeProvider\b|\bTask\s*\.\s*Delay\b"
        + @"|\bSystem\s*\.\s*(IO|Net)\b|\bFile\s*\.|\bHttpClient\b|\bConsole\s*\.",
        RegexOptions.CultureInvariant)]
    private static partial Regex Forbidden();
}
