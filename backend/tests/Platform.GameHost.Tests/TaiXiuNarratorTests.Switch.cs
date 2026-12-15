using System.Text.Json.Nodes;
using Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Games;

namespace Platform.GameHost.Tests;

public sealed partial class TaiXiuNarratorTests
{
    /// <summary>
    /// A narrator tells the maintenance only when a read of the game's switch ANSWERED closed (<see cref="GameSwitchCache.ReadClosed"/>):
    /// reads that fail past the bound that shuts a gate (<see cref="GameSwitchCache.StaleAfter"/>) are no maintenance — a database that is
    /// away is not the operator closing the game, and the money of Tài Xỉu reads the switch again where a round opens — so the zones
    /// watching a done round are told nothing; the switch then read closed is told at once.
    /// </summary>
    [Fact]
    public async Task A_switch_unread_past_the_gates_bound_tells_no_maintenance_and_one_then_read_closed_tells_it()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(7));
        rounds.Positions(70, Position(7, Side.Tai, 4_000));
        var switches = new SwitchByHand();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, switches: switches);
        var bettor = await harness.SubscribeAsync(7);
        var watcher = await harness.SubscribeAsync(9);
        await UntilSwitchReadAsync(() => switches.Answered > 0);

        // The switch cannot be read any more, for longer than a gate waits before it shuts.
        switches.Fault = new TimeoutException("the database did not answer");
        await UntilSwitchReadAsync(() => switches.Failed > 0);
        clock.Advance(GameSwitchCache.StaleAfter + TimeSpan.FromSeconds(1));

        // The round is refunded: a done round with zones watching, the switch looked at every step from now. The bettor's notice says
        // the narrator saw it; nothing more is told.
        rounds.Show(Voided(OpenRound(7)));
        Assert.Equal(["""[5,{"cmd":1,"mgs":"Phiên #7 đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại."}]"""], await bettor.TurnAsync());
        Assert.True(await watcher.QuietAsync(TimeSpan.FromSeconds(2)), "The maintenance was told on a switch nobody could read.");

        // The operator closed it, and it is read: told.
        switches.Open = false;
        switches.Fault = null;
        var told = await watcher.TurnAsync(TimeSpan.FromSeconds(10));
        Assert.Contains(told, frame => JsonNode.Parse(frame)![1]!["mgs"]?.GetValue<string>() == TaiXiuMessages.Maintenance);
    }

    /// <summary>Real time, as the switch's loop reads: within ten seconds.</summary>
    private static async Task UntilSwitchReadAsync(Func<bool> condition)
    {
        for (var waited = TimeSpan.Zero; !condition(); waited += TimeSpan.FromMilliseconds(50))
        {
            Assert.True(waited < TimeSpan.FromSeconds(10), "The switch's loop did not read it.");
            await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);
        }
    }

    /// <summary>The game's switch as the test sets it: open or closed, or a fault every read throws; what was read, counted.</summary>
    private sealed class SwitchByHand : IGameSwitches
    {
        private int _answered;
        private int _failed;
        private volatile bool _open = true;
        private volatile Exception? _fault;

        public bool Open { get => _open; set => _open = value; }

        public Exception? Fault { get => _fault; set => _fault = value; }

        public int Answered => Volatile.Read(ref _answered);

        public int Failed => Volatile.Read(ref _failed);

        public Task<GameSwitchRow?> ReadAsync(short gameId, CancellationToken cancellationToken)
        {
            if (Fault is { } fault)
            {
                Interlocked.Increment(ref _failed);
                return Task.FromException<GameSwitchRow?>(fault);
            }

            Interlocked.Increment(ref _answered);
            return Task.FromResult<GameSwitchRow?>(new GameSwitchRow(gameId, Open, DateTimeOffset.UnixEpoch, "a test", null));
        }
    }
}
