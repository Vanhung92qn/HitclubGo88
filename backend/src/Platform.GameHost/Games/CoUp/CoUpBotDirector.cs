using Games.CoUp;
using Games.CoUp.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.CoUp;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.CoUp;

/// <summary>
/// Cờ Úp's bots (docs/THIET-KE-CO-UP.md §10, step C2), directed by the host that drives the tables (it holds the game's lease): a person who
/// sits down alone at a public table is joined by a bot of the reserve after a few seconds (V332's settings; never at a private table); the
/// bot confirms, plays its moves through the store like a player — its brain given only what its seat sees (rule 17: the public board and
/// the captures as its screen shows them, <see cref="SeatSight"/>) — at a person's pace, answers a draw offer, and after a few rounds says
/// no to the next and goes back to the lobby. Under the admin's levers (D2, only while the lab is closed): Siêu cao thủ is also handed what
/// the face-down pieces really are (<see cref="SeatTruth"/>, rule 17 passed over on purpose, Q21), and in a round the store logged as a give
/// the bot plays to lose (<see cref="GiveBrain"/>) and takes no draw. It holds ten stakes and is paid from its own main wallet like anybody. Nothing of a bot lives
/// only here: its seat is a row; this host keeps only when it means to act, which another host makes up again after a hand-over.
/// </summary>
internal sealed partial class CoUpBotDirector(CoUpStore store, CoUpDriver driver, CoUpNarrator narrator, TimeProvider time, ILogger<CoUpBotDirector> logger)
    : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(500);
    public static readonly TimeSpan SettingsEvery = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan TouchEvery = TimeSpan.FromSeconds(10);

    /// <summary>A bot never thinks into its last seconds of a turn: past the turn's limit its bank would run ×2 or ×3.</summary>
    public static readonly TimeSpan TurnMargin = TimeSpan.FromSeconds(3);

    // A face-up piece's worth, for answering a draw offer only (the brains search with their own).
    private static readonly int[] Worth = [0, 100, 250, 250, 400, 450, 900, 0];
    private const int HiddenWorth = 333;

    // A bot accepts a draw when it is behind by this much material.
    private const int DrawWhenBehind = 300;

    private readonly CryptoRandomSource _random = new();
    private readonly Dictionary<long, Bot> _bots = [];
    private readonly Dictionary<long, DateTimeOffset> _joinAt = [];
    private readonly LogThrottle _failures = new(time, TimeSpan.FromSeconds(10));
    private CoUpBotSettings _settings = CoUpBotSettings.Off;
    private DateTimeOffset _settingsAt = DateTimeOffset.MinValue;
    private DateTimeOffset _touchedAt = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    if (driver.Lease is not null)
                    {
                        await StepAsync(stoppingToken);
                    }
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    Fail(ex);
                }

                await Task.Delay(Tick, time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stops: a bot's seat stays a row; the next host to drive the tables goes on with it.
        }
    }

    /// <summary>One look: the settings now and then, bots seated where a person waits, every bot's due step, the bots' seats kept seen.</summary>
    internal async Task StepAsync(CancellationToken stop)
    {
        var now = time.GetUtcNow();
        if (now - _settingsAt >= SettingsEvery)
        {
            _settings = await store.ReadBotSettingsAsync(stop);
            _settingsAt = now;
        }

        var work = await store.ReadBotWorkAsync(stop);
        await SeatAsync(work, stop);
        foreach (var seat in work.Bots)
        {
            try
            {
                await ActAsync(seat, work.Clock, stop);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                Fail(ex);
            }
        }

        foreach (var gone in _bots.Keys.Where(id => work.Bots.All(s => s.PlayerId != id)).ToList())
        {
            _bots.Remove(gone);
        }

        if (now - _touchedAt >= TouchEvery && work.Bots.Count > 0)
        {
            await store.TouchAsync([.. work.Bots.Select(s => s.PlayerId)], stop);
            _touchedAt = now;
        }
    }

    private async Task SeatAsync(CoUpBotWork work, CancellationToken stop)
    {
        foreach (var gone in _joinAt.Keys.Where(id => work.Lone.All(t => t.TableId != id)).ToList())
        {
            _joinAt.Remove(gone);
        }

        if (!_settings.Enabled)
        {
            return;
        }

        foreach (var lone in work.Lone)
        {
            if (_settings.StakeMax is { } most && lone.Stake > most)
            {
                continue;
            }

            if (!_joinAt.TryGetValue(lone.TableId, out var at))
            {
                at = lone.Since + Between(_settings.JoinMinMs, _settings.JoinMaxMs);
                _joinAt[lone.TableId] = at;
            }

            if (work.Clock < at)
            {
                continue;
            }

            // Ten stakes for this round and as many for the next: a bot that could not play again would leave at once.
            var free = await store.ReadFreeBotsAsync(checked(20 * lone.Stake), 1, stop);
            if (free.Count == 0)
            {
                continue;
            }

            var bot = free[0];
            var answer = await store.SitInGroupAsync(bot, new CoUpGroup(lone.Stake, lone.Minutes), stop);
            if (!answer.Done)
            {
                continue;
            }

            _joinAt.Remove(lone.TableId);
            if (answer.TableId != lone.TableId)
            {
                // Another table of the group took it: a bot only ever joins a person who waits.
                await store.LeaveAsync(bot, stop);
                continue;
            }

            _bots[bot] = NewBot(bot, lone.TableId);
            Log.Seated(logger, bot, lone.TableId, lone.Stake);
            narrator.Wake();
        }
    }

    private async Task ActAsync(CoUpBotSeat seat, DateTimeOffset clock, CancellationToken stop)
    {
        if (!_bots.TryGetValue(seat.PlayerId, out var bot) || bot.TableId != seat.TableId)
        {
            bot = NewBot(seat.PlayerId, seat.TableId);
            _bots[seat.PlayerId] = bot;
        }

        switch (seat.Phase)
        {
            case CoUpPhase.Waiting when seat.Seated == 1:
                // The person left: nobody to play with.
                await DoneAsync(await store.LeaveAsync(seat.PlayerId, stop));
                break;

            case CoUpPhase.Confirming when !seat.Confirmed && clock >= seat.PhaseAt + bot.Reply:
                await DoneAsync(await store.ConfirmAsync(seat.PlayerId, stop));
                break;

            case CoUpPhase.Playing:
                await PlayAsync(bot, seat, clock, stop);
                break;

            case CoUpPhase.Result when seat.Rematch == 0 && clock >= seat.PhaseAt + bot.Reply:
                bot.Played++;
                var again = _settings.Enabled && seat.Seated == 2 && bot.Played < bot.Rounds && _random.NextBelow(100) < _settings.RematchPercent;
                await DoneAsync(await store.RematchAsync(seat.PlayerId, again, stop));
                bot.Reply = Between(1500, 5000);
                break;
        }
    }

    private async Task PlayAsync(Bot bot, CoUpBotSeat seat, DateTimeOffset clock, CancellationToken stop)
    {
        if (await store.ReadTableAsync(seat.TableId, stop) is not { Round: { Status: CoUpRoundStatus.Playing } round } read
            || round.SideOf(bot.PlayerId) is not { } side)
        {
            return;
        }

        var board = round.Board();

        // What the levers say of this round (D2), read once a round: whether the bot plays it to lose, and Siêu cao thủ's truth.
        if (bot.RoundId != round.Id)
        {
            var levered = await store.ReadBotRoundAsync(round.Id, bot.PlayerId, bot.Skill == BrainSkill.SuperExpert, stop);
            (bot.RoundId, bot.Gives, bot.Truth) = (round.Id, levered.Gives, levered.Truth);
        }

        // A draw offered by the person waits for the bot's answer: yes only when it is clearly behind — never in a round it gives (a draw
        // is not the person's win).
        if (round.OfferBy is { } by && by != bot.PlayerId)
        {
            if (bot.Offer != round.OfferAt)
            {
                bot.Offer = round.OfferAt;
                bot.AnswerAt = clock + Between(2000, 6000);
            }
            else if (clock >= bot.AnswerAt)
            {
                await DoneAsync(await store.AnswerDrawAsync(bot.PlayerId, !bot.Gives && Material(board, side) < -DrawWhenBehind, stop));
            }

            return;
        }

        if (round.ToMove != side)
        {
            return;
        }

        var turn = (round.Id, round.Ply);
        if (bot.Turn != turn)
        {
            // A new turn: the brain starts at once, the move waits for a person's pace.
            var sight = SeatSight.Of(board, side, round.Moves.Where(m => m.Captured is not null).Select(m => new Capture(
                m.Ply, m.Ply % 2 == 1 ? Side.Red : Side.Black, m.Captured!.Value, m.CapturedHidden, m.To)));
            bot.Turn = turn;
            var brain = bot.Gives ? new GiveBrain() : bot.Truth is { } truth ? new SuperExpertBrain(truth) : bot.Brain;
            var random = _random;
            bot.Thinking = Task.Run(() => brain.Rank(sight, random), stop);

            // Never into the last seconds of the turn, counted from its start: past the turn's limit the bank runs ×2 or ×3.
            var start = round.TurnAt > clock ? round.TurnAt : clock;
            var latest = round.TurnAt + TimeSpan.FromMilliseconds(Math.Min(read.Table.Clock.TurnMs, round.BankOf(side))) - TurnMargin;
            var at = start + ThinkTime(board, side, round, bot.Skill);
            bot.MoveAt = at < latest ? at : latest;
            return;
        }

        if (clock < bot.MoveAt || bot.Thinking is not { IsCompleted: true } thinking)
        {
            return;
        }

        // Played, the turn is over; anything else — a step that failed, a refusal — and the turn is thought about again at the next tick.
        bot.Thinking = null;
        bot.Turn = null;
        foreach (var move in await thinking)
        {
            var answer = await store.PlayAsync(bot.PlayerId, move, Guid.NewGuid().ToString("N"), stop);
            if (answer.Done)
            {
                bot.Turn = turn;
                narrator.Wake();
                return;
            }

            // A repeat the rules refuse gives way to the next move; anything else (the turn is over, the round ended) ends the turn.
            if (answer.Refusal is not (CoUpRefusal.PerpetualCheck or CoUpRefusal.PerpetualChase or CoUpRefusal.Illegal))
            {
                return;
            }
        }
    }

    /// <summary>
    /// How long a bot thinks, as a person would: little with one move or at the opening, longer when something can be taken or it is in check,
    /// longer for the expert. The turn's limit bounds it where the move is planned.
    /// </summary>
    internal TimeSpan ThinkTime(Board board, Side side, CoUpRoundRow round, BrainSkill skill)
    {
        ArgumentNullException.ThrowIfNull(round);
        var legal = Moves.Legal(board, side);
        var (least, most) = legal.Count <= 1 ? (800, 1500)
            : round.Ply < 4 ? (1000, 2500)
            : Moves.InCheck(board, side) || legal.Any(m => board[m.To] is not null) ? (2000, 6000)
            : (1500, 5000);
        return Between(least, most) + (skill >= BrainSkill.Expert ? Between(500, 2000) : TimeSpan.Zero);
    }

    private Bot NewBot(long playerId, long tableId)
    {
        var skill = (BrainSkill)Math.Clamp((int)_settings.Skill, 1, 4);
        return new Bot(playerId, tableId, skill, Brains.Of(skill))
        {
            Rounds = _settings.RoundsMin + _random.NextBelow(Math.Max(1, _settings.RoundsMax - _settings.RoundsMin + 1)),
            Reply = Between(800, 2500),
        };
    }

    private TimeSpan Between(int leastMs, int mostMs) => TimeSpan.FromMilliseconds(leastMs + _random.NextBelow(Math.Max(1, mostMs - leastMs + 1)));

    /// <summary>The material on the board for <paramref name="side"/> less the other's (face-down pieces at an average worth).</summary>
    internal static int Material(Board board, Side side) =>
        board.Pieces().Sum(p => (p.Piece.Side == side ? 1 : -1) * (p.Piece.Kind == PieceKind.General ? 0 : p.Piece.Hidden ? HiddenWorth : Worth[(int)p.Piece.Kind]));

    private Task DoneAsync(CoUpAnswer answer)
    {
        if (answer.Done)
        {
            narrator.Wake();
        }

        return Task.CompletedTask;
    }

    private void Fail(Exception exception)
    {
        if (_failures.TryWrite(out var heldBack))
        {
            if (DatabaseWork.IsTransient(exception))
            {
                Log.Unavailable(logger, DatabaseWork.Describe(exception), heldBack);
            }
            else
            {
                Log.StepFailed(logger, exception, heldBack);
            }
        }
    }

    /// <summary>What this host means to do with one bot: where it sits, how many rounds it plays, and the turn it thinks about.</summary>
    private sealed class Bot(long playerId, long tableId, BrainSkill skill, ICoUpBrain brain)
    {
        public long PlayerId { get; } = playerId;

        public long TableId { get; } = tableId;

        public BrainSkill Skill { get; } = skill;

        public ICoUpBrain Brain { get; } = brain;

        public int Rounds { get; init; }

        public int Played { get; set; }

        public TimeSpan Reply { get; set; }

        public (long Round, int Ply)? Turn { get; set; }

        public Task<IReadOnlyList<Move>>? Thinking { get; set; }

        public DateTimeOffset MoveAt { get; set; }

        public DateTimeOffset? Offer { get; set; }

        public DateTimeOffset AnswerAt { get; set; }

        /// <summary>The round the levers below were read for.</summary>
        public long? RoundId { get; set; }

        /// <summary>The bot plays this round to lose (lever 5, decided when the round started).</summary>
        public bool Gives { get; set; }

        /// <summary>What the round's face-down pieces really are — Siêu cao thủ's only, held in this process, never logged.</summary>
        public SeatTruth? Truth { get; set; }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Co Up bot {BotId} sat down at table {TableId} (stake {Stake}) where a person waited")]
        public static partial void Seated(ILogger logger, long botId, long tableId, long stake);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A step of Co Up's bots could not reach the database: {Reason}; tried again at the next tick ({HeldBack} held back)")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A step of Co Up's bots failed; tried again at the next tick ({HeldBack} held back)")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);
    }
}
