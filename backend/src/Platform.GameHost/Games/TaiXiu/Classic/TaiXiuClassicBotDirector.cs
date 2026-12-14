using System.Collections.Concurrent;
using System.Globalization;
using Games.TaiXiu;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Games.TaiXiu.Classic;

/// <summary>
/// Drives the Tài Xỉu bots (P7a). It runs on every host but places bets only while THIS host holds the round lease (so one
/// population bets, not one per colour), and only when <see cref="TaiXiuBotOptions.Enabled"/>. Each open round it draws a
/// plan (<see cref="TaiXiuClassicBotPlan"/>) and places the bets across the betting window through the real <see cref="BetWriter"/>,
/// as the bot players — funded kind = 2 accounts with live logins — so the money goes through the ledger exactly as a
/// person's would. It has no edge: the plan never sees the dice or anyone's money.
/// </summary>
internal sealed partial class TaiXiuClassicBotDirector(
    NpgsqlDataSource dataSource,
    TaiXiuRoundView view,
    RoundDriver driver,
    BetWriter betWriter,
    BotFund fund,
    BotBetBudget budget,
    CrowdSettingsStore settingsStore,
    TaiXiuBotChatter chatter,
    TaiXiuBotOptions options,
    BusinessCalendar calendar,
    IConfiguration configuration,
    TimeProvider time,
    ILogger<TaiXiuClassicBotDirector> logger) : BackgroundService
{
    /// <summary>The game id Tài Xỉu drives (game.game_switch): used to pick the bots roaming in Tài Xỉu now.</summary>
    private const long TaiXiuGameId = 100;

    private static readonly TimeSpan RosterRefresh = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RefillEvery = TimeSpan.FromMinutes(1);

    /// <summary>The least time between two lines of idle banter (<see cref="NextIdleChat"/>).</summary>
    internal static readonly TimeSpan IdleChatEvery = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How often a bettor, as it bets, also calls the side it took (the room budget gates the real rate) — and a big name of
    /// the crowd its big entry's side, when the crowd chats in the face bots' place (TaiXiuClassicCrowdChatter).
    /// </summary>
    internal const int CallChatChance = 30;

    private readonly Random _rng = new();
    private readonly ConcurrentDictionary<long, Task> _rounds = new();
    private List<Bot> _roster = [];
    private Task _refill = Task.CompletedTask;

    /// <summary>The room's settings as last read (a round's), for the wallets the tiers are kept in; null before the first.</summary>
    private CrowdSettings? _settings;

    private readonly record struct Bot(long PlayerId, long LoginId, BotPersona Persona);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled)
        {
            Log.Disabled(logger);
            return;
        }

        // One game at a time (owner, 2026-10-15): a list that leaves Tài Xỉu out keeps its bots off — never placed here and
        // elsewhere at once.
        if (BotGames.NamedActiveGames(configuration, TaiXiuGameId) is not { } games)
        {
            Log.NotNamed(logger, configuration[BotGames.ActiveGamesKey] ?? "");
            return;
        }

        await RefreshRosterAsync(stoppingToken).ConfigureAwait(false);
        var nextRefresh = time.GetUtcNow() + RosterRefresh;
        var nextRefill = time.GetUtcNow() + RefillEvery;
        var nextIdleChat = time.GetUtcNow() + IdleChatEvery;
        var lastSid = -1L;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await view.NextReadAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            var now = time.GetUtcNow();
            if (now >= nextRefresh)
            {
                await RefreshRosterAsync(stoppingToken).ConfigureAwait(false);
                nextRefresh = now + RosterRefresh;
            }

            var lease = driver.Lease;

            // Refill depleted bots (owner's decision B: no loss cap, so a losing bot is topped up, not stopped). Only the
            // lease-holder mints — one host, keyed per cycle, so nothing double-mints — and it runs off the betting loop:
            // in steady state the balance read finds nobody low and returns at once; a burst must not delay bets.
            if (lease is not null && now >= nextRefill && _refill.IsCompleted && _roster.Count > 0)
            {
                // The bots in Tài Xỉu now: a bot in another game holds no Tài Xỉu wallet's worth until it comes back.
                var roster = Roaming(now, games);
                // The cycle is bucketed to the minute (our cadence), not the second: at a lease hand-over two hosts may both
                // refill the same depleted bot in the same window; a shared per-minute key makes the second mint a no-op
                // (already applied) instead of a second, differently-keyed top-up that would both commit.
                var cycle = (now.ToUnixTimeSeconds() / 60).ToString(CultureInfo.InvariantCulture);
                _refill = Task.Run(() => RefillSafeAsync(roster, cycle, stoppingToken), stoppingToken);
                nextRefill = now + RefillEvery;
            }

            // Idle banter between the calls of a round: a random bot on the lease-holder, the room budget gating the rate.
            // Fire and forget — chat never blocks the loop.
            if (chatter.Enabled && lease is not null && now >= nextIdleChat && _roster.Count > 0)
            {
                var bot = _roster[Random.Shared.Next(_roster.Count)];
                _ = chatter.TrySayAsync(bot.PlayerId, TaiXiuChatEvent.Idle, Slang(bot.Persona), stoppingToken);
                nextIdleChat = NextIdleChat(now);
            }

            var round = view.Current;
            if (lease is null || round is not { Status: RoundStatus.Open } || round.Sid == lastSid || now >= round.ClosesAt)
            {
                continue;
            }

            lastSid = round.Sid;
            var here = Roaming(now, games);
            if (here.Count == 0)
            {
                // Every bot is roaming in another game right now: Tài Xỉu sits this round out.
                continue;
            }

            var current = round;
            var held = lease;
            var task = Task.Run(() => RunRoundSafeAsync(current, here, held, stoppingToken), stoppingToken);
            _rounds[round.Sid] = task;
            Prune();
        }

        await Task.WhenAll(_rounds.Values).ConfigureAwait(false);
        await _refill.ConfigureAwait(false);
    }

    private async Task RefillSafeAsync(IReadOnlyList<Bot> roster, string cycle, CancellationToken stop)
    {
        try
        {
            // Each tier to its own wallet (a whale stakes tens of millions); the host's floor and target until the room's
            // settings are known.
            var regularMean = _settings is { } settings ? CrowdPlan.MeanShare(settings) : 0;
            var refilled = 0;
            foreach (var tier in roster.GroupBy(bot => bot.Persona))
            {
                var (floor, to) = BotPersonas.TaiXiuWallet(tier.Key, regularMean, options.RefillFloor, options.RefillTo);
                refilled += await fund.RefillAsync([.. tier.Select(bot => bot.PlayerId)], floor, to, cycle, stop).ConfigureAwait(false);
            }

            if (refilled > 0)
            {
                Log.Refilled(logger, refilled);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host is stopping; the next lease-holder refills on its own cadence.
        }
        catch (Exception ex)
        {
            // The read that opens a refill cycle failed (per-bot failures are handled inside the fund); try next cycle.
            Log.RefillCycleFailed(logger, ex);
        }
    }

    private async Task RunRoundSafeAsync(RoundRecord round, IReadOnlyList<Bot> roster, TaiXiuLease lease, CancellationToken stop)
    {
        try
        {
            await RunRoundAsync(round, roster, lease, stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host is stopping: the round the lease-holder is handing over will be finished or voided by whoever takes it.
        }
        catch (Exception ex)
        {
            Log.RoundFailed(logger, ex, round.Sid);
        }
    }

    private async Task RunRoundAsync(RoundRecord round, IReadOnlyList<Bot> roster, TaiXiuLease lease, CancellationToken stop)
    {
        // The room's one set of knobs (game.crowd_settings), read every round as the crowd reads it: off, no bot bets.
        var read = await settingsStore.ReadAsync(TaiXiuClassicGame.GameId, stop).ConfigureAwait(false);
        _settings = read;
        if (read is not { Enabled: true } settings)
        {
            return;
        }

        var hour = TimeZoneInfo.ConvertTime(round.OpensAt, calendar.TimeZone).Hour;
        var drawn = TaiXiuClassicBotPlan.ForRound(round.Parameters, roster.Count, hour, settings, _rng);
        var plan = drawn.Placements;
        if (plan.Count == 0)
        {
            return;
        }

        // Each bettor index maps to a distinct bot: shuffle a copy and take as many as the plan uses.
        var bettors = 0;
        foreach (var placement in plan)
        {
            bettors = Math.Max(bettors, placement.Bettor + 1);
        }

        var pick = roster.ToArray();
        Shuffle(pick);

        var placed = 0;
        var chatted = new HashSet<int>();
        foreach (var placement in plan.OrderBy(p => p.Delay))
        {
            var due = round.OpensAt + placement.Delay;
            var wait = due - time.GetUtcNow();
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, time, stop).ConfigureAwait(false);
            }

            // Still our round, still our lease, still taking bets: otherwise stop — the other host, or the next round, is on it.
            if (stop.IsCancellationRequested
                || driver.Lease is not { } now || now.HolderId != lease.HolderId
                || view.Current is not { Status: RoundStatus.Open } open || open.Sid != round.Sid
                || time.GetUtcNow() >= round.ClosesAt)
            {
                break;
            }

            // The system's bot bet budget (Bots:BetsPerSecond, every game together): refused, this bet is skipped, never queued.
            if (!budget.TryTake(TaiXiuGameId))
            {
                continue;
            }

            var bot = pick[placement.Bettor];
            var amount = BotPersonas.HumanStake(bot.Persona, drawn.RegularMean, round.Parameters.MinimumStake, Random.Shared);
            var request = new BetRequest(Guid.NewGuid(), bot.LoginId, bot.PlayerId, placement.Side, amount);
            // Fire, do not await: a bettor does not wait in line for the last one's batch to commit. BetWriter batches
            // these, never throws, and answers "busy" if its queue is full (the bet is simply dropped — a bot, no one waiting).
            _ = betWriter.PlaceAsync(round.Id, request);
            placed++;

            // Now and then this bettor calls the side it took — once a round, correct to the bot (the side it actually bet),
            // the room budget and the narrator gating the real rate. Fire and forget: chat never blocks or breaks a bet.
            if (chatter.Enabled && chatted.Add(placement.Bettor) && Random.Shared.Next(100) < CallChatChance)
            {
                var call = placement.Side == Side.Tai ? TaiXiuChatEvent.CallTai : TaiXiuChatEvent.CallXiu;
                _ = chatter.TrySayAsync(bot.PlayerId, call, Slang(bot.Persona), stop);
            }
        }

        Log.RoundPlayed(logger, round.Sid, bettors, placed);
    }

    private async Task RefreshRosterAsync(CancellationToken stop)
    {
        try
        {
            var bots = new List<Bot>();
            await using var command = dataSource.CreateCommand(
                """
                SELECT DISTINCT ON (p.id) p.id, l.id
                  FROM identity.player AS p
                  JOIN identity.login AS l ON l.player_id = p.id AND l.revoked_at IS NULL
                 WHERE p.kind = 2
                 ORDER BY p.id, l.id
                """);
            await using var reader = await command.ExecuteReaderAsync(stop).ConfigureAwait(false);
            while (await reader.ReadAsync(stop).ConfigureAwait(false))
            {
                var playerId = reader.GetInt64(0);
                bots.Add(new Bot(playerId, reader.GetInt64(1), BotPersonas.Of(playerId)));
            }

            _roster = bots;
            Log.Roster(logger, bots.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            // Keep the roster we have; try again next cycle. A read that fails does not stop the bots already known.
            Log.RosterFailed(logger, ex);
        }
    }

    // A bot bets under its roster login, which must be live: the worker keeps every bot's login in use and alive
    // (Platform.Infrastructure.Identity.BotLoginKeeper, V018), whether this director's bots are on or not.

    // The bots roaming in Tài Xỉu at this moment (BotPresence partitions the population across the games that run bots).
    private List<Bot> Roaming(DateTimeOffset now, IReadOnlyList<long> games)
    {
        var roster = _roster;
        var here = new List<Bot>(roster.Count);
        foreach (var bot in roster)
        {
            if (BotPresence.CurrentGame(bot.PlayerId, now, games) == TaiXiuGameId)
            {
                here.Add(bot);
            }
        }

        return here;
    }

    private void Shuffle(Bot[] bots)
    {
        for (var i = bots.Length - 1; i > 0; i--)
        {
            var j = _rng.Next(i + 1);
            (bots[i], bots[j]) = (bots[j], bots[i]);
        }
    }

    /// <summary>
    /// When idle banter is due again after a line at <paramref name="now"/>: every few seconds, never in step. The crowd's names
    /// keep this cadence when they chat in the face bots' place (TaiXiuClassicCrowdChatter).
    /// </summary>
    internal static DateTimeOffset NextIdleChat(DateTimeOffset now) => now + IdleChatEvery + TimeSpan.FromMilliseconds(Random.Shared.Next(3_000));

    // Whether a line of this tier reaches for slang; Random.Shared is thread-safe (the round tasks run in parallel).
    private static bool Slang(BotPersona persona) => Random.Shared.Next(100) < BotPersonas.SlangChance(persona);

    private void Prune()
    {
        foreach (var (sid, task) in _rounds)
        {
            if (task.IsCompleted)
            {
                _rounds.TryRemove(sid, out _);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu bots are off (TaiXiu:Bots:Enabled is not true)")]
        public static partial void Disabled(ILogger logger);

        [LoggerMessage(Level = LogLevel.Error, Message = "Tài Xỉu bots stay off: Bots:ActiveGames ('{Games}') does not name game 100 — a bot is in one game at a time, and a game left out of the list counts itself in nowhere")]
        public static partial void NotNamed(ILogger logger, string games);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu bots: roster of {Count} bot(s)")]
        public static partial void Roster(ILogger logger, int count);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu bots: could not read the roster; keeping the one in hand")]
        public static partial void RosterFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu bots: topped up {Count} depleted bot(s)")]
        public static partial void Refilled(ILogger logger, int count);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu bots: refill cycle could not start; retrying next cycle")]
        public static partial void RefillCycleFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Tài Xỉu bots: round #{Sid} drew {Bettors} bettor(s), {Placed} bet(s) placed")]
        public static partial void RoundPlayed(ILogger logger, long sid, int bettors, int placed);

        [LoggerMessage(Level = LogLevel.Error, Message = "Tài Xỉu bots: round #{Sid} failed")]
        public static partial void RoundFailed(ILogger logger, Exception exception, long sid);
    }
}
