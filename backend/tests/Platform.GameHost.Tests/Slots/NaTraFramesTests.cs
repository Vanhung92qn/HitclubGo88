using System.Globalization;
using System.Security.Cryptography;
using Games.Slots.Cc30;
using Games.Slots.NaTra;
using Platform.GameHost.Games.Slots.NaTra;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/THIET-KE-SLOT-CC30.md §8): the five sessions the old server played for Na Tra's tutorial
/// (<see cref="NaTraRecording"/>), each frame read for what it drew, played again through <see cref="NaTraGame"/> with exactly
/// those draws, and framed by <see cref="NaTraFrames"/> — which must write every key the old server wrote but the trial's own,
/// with the same value, and no other.
/// </summary>
public sealed class NaTraFramesTests
{
    private static readonly CoinBet Bet = NaTraGame.Ladder.Of("55")!.Value;

    public static TheoryData<int> Sessions => [0, 1, 2, 3, 4];

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(NaTraRecording.Sha256, Convert.ToHexStringLower(SHA256.HashData(NaTraRecording.Bytes)));
        Assert.Equal([1, 1, 8, 8, 10], NaTraRecording.Sessions.Select(session => session.Count));
    }

    [Theory]
    [MemberData(nameof(Sessions))]
    public void A_recorded_session_is_framed_key_for_key_as_the_old_server_framed_it(int session)
    {
        var game = new NaTraGame();
        var frames = new NaTraFrames();
        long sessionWon = 0;
        string? state = null;
        var framed = 0;
        foreach (var recorded in NaTraRecording.Steps().Where(step => step.Session == session))
        {
            var random = new Exactly(recorded.Draws);
            var step = recorded.Command == PlayCommand.NormalSpin
                ? game.Spin(Bet, Cc30SlotLevers.None, random)
                : game.Advance(state!, recorded.Command, recorded.Argument, random);
            Assert.NotNull(step);

            // The pool as the old server held it then: what its frame says was paid, less what the house added.
            long jackpotWon = 0;
            if (step.Pop is { } pop)
            {
                var recordedPop = decimal.Parse(recorded.Frame["jp"]!.AsArray()[^1]!.GetValue<string>().Split(';')[1], NumberStyles.Float, CultureInfo.InvariantCulture);
                jackpotWon = checked((long)recordedPop - pop.Boost);
            }

            sessionWon += step.Won + jackpotWon + (step.Pop?.Boost ?? 0);
            var played = new Cc30SlotPlayed(
                1, Guid.NewGuid(), NaTraGame.Gid, Bet.BetLevel, Bet.ExtraLevel, recorded.At + 1, recorded.CommandId, recorded.Command,
                step.Shown, step.Won, step.Pop?.Tier, jackpotWon, step.Pop?.Boost ?? 0, sessionWon, step.Next is null);
            NaTraRecording.AssertFramed(recorded.Frame, frames.Step(played, NaTraRecording.UserId), $"session {session} frame {recorded.At + 1}", trial: false);
            state = step.State;
            framed++;
        }

        Assert.Equal(NaTraRecording.Sessions[session].Count, framed);
        Assert.Equal(NaTraPhase.Finished, NaTraGame.Read(state!).Phase);
    }

    [Fact]
    public void The_join_offers_the_clients_bets()
    {
        var extend = new NaTraFrames().Extend();
        // Config9929.ts:27-43 BETS and EXTRA_BETS, as the join must name them (DIR:318-327).
        Assert.Equal("1;25,2;125,3;250,4;1250,5;2500,6;12500,7;25000", extend["mb"]!.GetValue<string>());
        Assert.Equal("1;8,2;18,3;38,4;68,5;88", extend["eb"]!.GetValue<string>());
    }
}
