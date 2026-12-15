using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Games.Slots.Tests;

/// <summary>
/// Every version of the family as it reads its draws, frozen before Thần Tài takes a second version (docs/cong/SO-LUAT-NHOM-A.md §22):
/// its stakes and lines, then seeded draws at every stake on every line and on fewer, the jackpot's draw, a bonus round where one
/// opens and, for a version with a chain, its free spins, each read in full into one digest a version. A table, a weight, a line, the
/// reading of a line or what an outcome carries that changes turns its version's digest. The versions are named here, so a version
/// that joins the family changes no digest.
/// </summary>
public sealed class SlotMachinesGoldenTests
{
    private const int DrawsAStake = 3_000;

    [Theory]
    [InlineData(199, "e2f02b4233c22a062aadf90e7f40ddbe333a0b15234392c04c41574ed437b781")]
    [InlineData(202, "e0734b1e3de1038796da7bdf669229a0312be4670b2a60bb07c750452d4ee7e9")]
    [InlineData(204, "4dd6ca9656b68486dd699fdb36147c2e5d82f448586d3bde0f0e1fda99a581d2")]
    [InlineData(205, "9d626ec48061685420624643b2a028d6c6f760a7061c3384ac57f3ab42b25386")]
    [InlineData(217, "bfdbe3cca7a2cbff19cc1ed7c9b64ee625e8378c8ab201c5601dcb3e82652ef9")]
    [InlineData(218, "9680f674be32f5f4021b32eba7d04be02456726505e24650aa3f3b170b4f6d1a")]
    [InlineData(219, "7de1e62e322850bda0360bf24315efcaffc617d700f65403244c5963cff0e06c")]
    [InlineData(2202, "c1bbe0f68dc307c20d4c7af923405326bdf23da63dd20ac1edcee040ebc653e5")]
    public void Each_version_reads_its_draws_as_it_did(int gameId, string digest)
    {
        var machine = SlotMachines.Of(gameId) ?? throw new InvalidOperationException($"No version {gameId}.");
        var read = Digest(machine);
        Assert.True(read == digest, $"Version {gameId} reads its draws to {read}.");
    }

    private static string Digest(ISlotMachine machine)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var text = new StringBuilder();
        void Write()
        {
            hash.AppendData(Encoding.UTF8.GetBytes(text.Append('\n').ToString()));
            text.Clear();
        }

        text.Append(CultureInfo.InvariantCulture, $"game {machine.GameId} stakes {string.Join(',', machine.Stakes)} free {machine.HasFreeSpins} bots {machine.JackpotBots} gamble {machine.Gamble?.MostPicks} bonus {machine.Bonus is not null} chain {machine.Chain is not null}");
        Write();
        foreach (var line in machine.Lines)
        {
            text.Append("line ").AppendJoin(',', line);
            Write();
        }

        var random = new SeededRandom(20261215 + machine.GameId);
        var count = machine.Lines.Count;
        foreach (var stake in machine.Stakes)
        {
            for (var draw = 0; draw < DrawsAStake; draw++)
            {
                // Every line most of the time, fewer now and then where the version takes fewer: a line not played pays nothing.
                IReadOnlyList<int> lines = [.. Enumerable.Range(0, count)];
                if (draw % 4 == 3 && machine.TotalBet(stake, [.. Enumerable.Range(0, 1 + (draw % count))]) is not null)
                {
                    lines = [.. Enumerable.Range(0, 1 + (draw % count))];
                }

                Assert.NotNull(machine.TotalBet(stake, lines));
                var symbols = draw % 500 == 7 ? machine.DrawJackpot(random, lines) : machine.Draw(random);
                Assert.True(machine.Accepts(symbols));
                var outcome = machine.Evaluate(symbols, stake, lines);
                text.Append(CultureInfo.InvariantCulture, $"stake {stake} lines {lines.Count} draw ").AppendJoin(',', symbols);
                Read(text, outcome);
                text.Append(" says ").Append(machine.Describe(symbols, outcome.Jackpot, outcome.OpensBonus))
                    .Append(" history ").AppendJoin(',', machine.HistorySymbols(symbols));
                if (outcome.OpensBonus && machine.Bonus is { } bonus)
                {
                    var round = bonus.Draw(random, outcome.BonusSymbols);
                    text.Append(CultureInfo.InvariantCulture, $" bonus pays {bonus.Pays(round, stake, lines.Count)}");
                }

                Write();
                if (machine.Chain is { } chain && draw % 10 == 0)
                {
                    var state = ChainState.Opened(1 + (draw / 10 % 2));
                    for (var free = 0; free < 5; free++)
                    {
                        var freeSymbols = chain.DrawFree(random, state);
                        Assert.True(chain.AcceptsFree(freeSymbols, state));
                        text.Append(CultureInfo.InvariantCulture, $"free {state.StickyReels}x{state.Multiplier} draw ").AppendJoin(',', freeSymbols);
                        Read(text, chain.EvaluateFree(freeSymbols, stake, lines, state.Multiplier));
                        Write();
                        state = chain.After(state, freeSymbols);
                    }
                }
            }
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static void Read(StringBuilder text, SpinOutcome outcome)
    {
        text.Append(CultureInfo.InvariantCulture, $" won {outcome.Won} pop {outcome.Jackpot} free {outcome.FreeSpins}x{outcome.FreeSpinMultiplier} bonus {outcome.BonusSymbols} lines");
        foreach (var line in outcome.Lines)
        {
            text.Append(CultureInfo.InvariantCulture, $" {line.Line}:{line.Amount}:{line.Jackpot}");
        }
    }
}
