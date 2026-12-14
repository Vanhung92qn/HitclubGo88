using System.Globalization;
using Games.TaiXiu;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Games.TaiXiu.Classic;

/// <summary>
/// Drives the Tài Xỉu crowd (P7c §5; docs/THIET-KE-P7C.md): the two crowd pools bet REAL money, a chunk at a time, through the
/// real <see cref="BetWriter"/> — each chunk one bet, one game.bet row — while the display shows each chunk as the shares it
/// was split into, under the names of crowd identities (stored with the chunk BEFORE its bet: <see cref="TaiXiuClassicCrowdStore"/>).
/// <list type="bullet">
/// <item>Only the host that holds the round lease runs it, and only while the game's settings say so (game.crowd_settings,
///   read at every round: the operator's and, later, the admin pages' knobs; <c>enabled</c> false by default).</item>
/// <item>Each side bets its planned base (<see cref="CrowdPlan"/>), more and more towards the close, its last chunk 1–2 s
///   before betting closes — so the balancing that refunds the heavier side from its last bet meets a pool's chunk first.</item>
/// <item>The lighter side also leans against the room, a share of the lean each chunk and never in the last seconds (the
///   owner's "bơm từ từ"); the pools never lean more than the round's loss ceiling (the store refuses it).</item>
/// <item>The crowd shows the room's names less the face bots' part while those run (<see cref="TaiXiuBotOptions.Enabled"/>),
///   every name when they do not.</item>
/// <item>Big entries (P7d; docs/THIET-KE-BOT-CHUNG.md §3.2): a few chunks a round of ONE share each under a big name, at times
///   of their own (<see cref="CrowdBigPlan"/>) and never in the quiet end — written like every chunk, and skipped, never made
///   smaller, when the loss ceiling has no room for them.</item>
/// <item>A chunk whose outcome is not known is abandoned, never sent again: its request id is never reused (a reused one
///   would abort the whole batch it joins, people's bets with it).</item>
/// </list>
/// It has no edge: it never sees the dice nor anyone's bet — only the two totals every player sees, and its own pools.
/// </summary>
internal sealed partial class TaiXiuClassicCrowdDirector(
    TaiXiuClassicCrowdStore store,
    CrowdSettingsStore settingsStore,
    NpgsqlDataSource dataSource,
    TaiXiuRoundView view,
    RoundDriver driver,
    BetWriter betWriter,
    BotFund fund,
    BotBetBudget budget,
    CrowdTimeline uses,
    TaiXiuClassicCrowdChatter chat,
    TaiXiuBotOptions botOptions,
    BusinessCalendar calendar,
    TimeProvider time,
    ILogger<TaiXiuClassicCrowdDirector> logger) : BackgroundService
{
    /// <summary>The pools and identities are read again this often (create-crowd may add identities at any time).</summary>
    private static readonly TimeSpan CastRefresh = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan LoginKeep = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan RefillEvery = TimeSpan.FromMinutes(1);

    /// <summary>No chunk is sent closer to the close than this: it would only meet a closed round.</summary>
    private static readonly TimeSpan TooLate = TimeSpan.FromMilliseconds(300);

    /// <summary>A chunk later than this on its planned time is skipped, not sent at once (a round taken over mid-way).</summary>
    private static readonly TimeSpan LateSlack = TimeSpan.FromMilliseconds(500);

    /// <summary>How many more identities a round draws its names from than it shows: names come and go between rounds.</summary>
    private const double PresenceMargin = 1.3;

    private CrowdPools? _pools;
    private IReadOnlyList<CrowdIdentity> _identities = [];
    private CrowdSettings? _settings;
    private Task _round = Task.CompletedTask;
    private Task _refill = Task.CompletedTask;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var nextCast = DateTimeOffset.MinValue;
        var nextKeep = DateTimeOffset.MinValue;
        var nextRefill = DateTimeOffset.MinValue;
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

            // Nothing here for a host that does not drive the rounds: not even a read.
            if (driver.Lease is not { } lease)
            {
                continue;
            }

            var now = time.GetUtcNow();
            if (now >= nextCast)
            {
                await RefreshCastAsync(stoppingToken).ConfigureAwait(false);
                nextCast = now + CastRefresh;
            }

            if (now >= nextKeep && _pools is { } kept)
            {
                await KeepLoginsAsync(kept, stoppingToken).ConfigureAwait(false);
                nextKeep = now + LoginKeep;
            }

            // The pools topped up while the crowd is on, off the betting loop, keyed per minute so two hosts never both mint.
            if (now >= nextRefill && _refill.IsCompleted && _pools is { } funded && _settings is { Enabled: true } on)
            {
                var cycle = (now.ToUnixTimeSeconds() / 60).ToString(CultureInfo.InvariantCulture);
                _refill = Task.Run(() => RefillSafeAsync(funded, on, cycle, stoppingToken), stoppingToken);
                nextRefill = now + RefillEvery;
            }

            var round = view.Current;

            // The crowd's names chat in the face bots' place (TaiXiuClassicCrowdChatter): in the room of the round read, from here.
            chat.Idle(round?.Id, now, stoppingToken);

            if (round is not { Status: RoundStatus.Open } || round.Sid == lastSid || !_round.IsCompleted
                || -view.Since(round.ClosesAt) <= TooLate)
            {
                continue;
            }

            lastSid = round.Sid;
            _round = Task.Run(() => RunRoundSafeAsync(round, lease, stoppingToken), stoppingToken);
        }

        await _round.ConfigureAwait(false);
        await _refill.ConfigureAwait(false);
    }

    private async Task RunRoundSafeAsync(RoundRecord round, TaiXiuLease lease, CancellationToken stop)
    {
        try
        {
            await RunRoundAsync(round, lease, stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host is stopping: whoever takes the lease goes on from the round's chunks.
        }
        catch (Exception ex)
        {
            Log.RoundFailed(logger, ex, round.Sid);
        }
    }

    private async Task RunRoundAsync(RoundRecord round, TaiXiuLease lease, CancellationToken stop)
    {
        var settings = await settingsStore.ReadAsync(TaiXiuClassicGame.GameId, stop).ConfigureAwait(false);
        _settings = settings;
        if (settings is not { Enabled: true })
        {
            return;
        }

        // On, and nothing to bet with or show: the pools or identities may have been made since the last read (create-crowd,
        // create-crowd-pools) — read them now, not at the next refresh.
        if (_pools is null || _identities.Count == 0)
        {
            await RefreshCastAsync(stop).ConfigureAwait(false);
        }

        if (_pools is not { } pools)
        {
            Log.NoPools(logger, round.Sid);
            return;
        }

        var random = new Random();
        var hour = TimeZoneInfo.ConvertTime(round.OpensAt, calendar.TimeZone).Hour;
        // The face bots take their part of the room's names while they run; with them off, the crowd takes every name.
        var plan = CrowdPlan.ForRound(settings, hour, round.Parameters.Betting, botOptions.Enabled, random);
        var entries = CrowdBigPlan.ForRound(settings, hour, round.Parameters.Betting, random);
        var crowd = _identities;
        var identities = crowd;
        if (uses.IsOn)
        {
            // The names are split between the games (Crowd:Uses; docs/THIET-KE-BOT-CHUNG.md §2.2): a round draws only those free
            // at its opening — in no seated game's seats or guests now, racing in no virtual top today. Not split: every name.
            identities = CrowdNames.Free(identities, round.OpensAt, uses, calendar);
        }

        var presence = Math.Min(1.0, PresenceMargin * (plan.TaiBettors + plan.XiuBettors) / Math.Max(1, identities.Count));
        // The room the crowd's names chat in while this round is the current one (TaiXiuClassicCrowdChatter): the names the round may
        // show, and the big names — Tài Xỉu's alone (CrowdNames hands them to no other game), so they talk here too.
        IReadOnlyList<CrowdIdentity> room = uses.IsOn ? [.. identities, .. crowd.Where(identity => CrowdSplit.IsBigName(identity.Id))] : identities;
        chat.SetRoom(round.Id, room, presence);

        // A round taken over mid-way goes on from what it has shown: a name keeps its side, its chunks keep their numbers. A big
        // name shown is an entry taken, never a name a chunk repeats.
        var (shownTai, shownXiu) = await store.ReadShownAsync(round.Id, stop).ConfigureAwait(false);
        var tai = new CrowdCast(CrowdSplit.Names(identities, round.Id, Side.Tai, round.OpensAt, presence), shownTai.Where(id => !CrowdSplit.IsBigName(id)));
        var xiu = new CrowdCast(CrowdSplit.Names(identities, round.Id, Side.Xiu, round.OpensAt, presence), shownXiu.Where(id => !CrowdSplit.IsBigName(id)));

        // The big names, in the room at the opening as the crowd's names are (no other game ever takes one: CrowdNames).
        var big = new CrowdBigCast(
            CrowdSplit.BigNames(crowd, round.Id, Side.Tai, round.OpensAt, presence),
            CrowdSplit.BigNames(crowd, round.Id, Side.Xiu, round.OpensAt, presence),
            shownTai.Concat(shownXiu));

        var tally = new Tally();
        foreach (var (at, slot, entry) in Timeline(plan.Slots, entries))
        {
            var late = view.Since(round.OpensAt) - at;
            if (late > LateSlack)
            {
                // Its time has passed — before this host had the round, or behind a slow chunk: the next one is on time.
                continue;
            }

            if (late < TimeSpan.Zero)
            {
                await Task.Delay(-late, time, stop).ConfigureAwait(false);
            }

            // Still our lease, still this round, still taking bets — on the database's clock: otherwise this round is done.
            var untilClose = -view.Since(round.ClosesAt);
            if (stop.IsCancellationRequested
                || driver.Lease is not { } held || held.HolderId != lease.HolderId
                || view.Current is not { Status: RoundStatus.Open } open || open.Id != round.Id
                || untilClose <= TooLate)
            {
                break;
            }

            if (entry is { } bigEntry)
            {
                await EnterAsync(round.Id, pools, settings, bigEntry, big, tally, stop).ConfigureAwait(false);
                continue;
            }

            // The system's bot bet budget (every game together): refused, this chunk is skipped, never queued.
            if (!budget.TryTake(TaiXiuClassicGame.GameId))
            {
                tally.Skipped++;
                continue;
            }

            var cast = slot.Side == Side.Tai ? tai : xiu;
            var noise = CrowdPlan.CounterNoiseLow + (random.NextDouble() * (CrowdPlan.CounterNoiseHigh - CrowdPlan.CounterNoiseLow));
            CrowdDraw? drawn = null;
            long counter = 0;
            var written = await store.WriteChunkAsync(
                round.Id,
                pools,
                slot.Side,
                settings.CounterCap,
                standing =>
                {
                    counter = CrowdPlan.Counter(standing.TaiStake, standing.XiuStake, slot.Side, untilClose, settings, noise);
                    drawn = cast.Draw(
                        slot.BaseAmount,
                        slot.Newcomers,
                        counter,
                        standing.Headroom(slot.Side, settings.CounterCap),
                        settings.ShareMax,
                        round.Parameters.MinimumStake,
                        random);
                    return drawn?.Shares;
                },
                time.GetUtcNow(),
                stop).ConfigureAwait(false);
            if (written is null || drawn is null)
            {
                tally.Declined++;
                continue;
            }

            cast.Keep(drawn);
            tally.Counter += counter;
            // Awaited: the next chunk is decided on what this one became.
            await PlaceAsync(round.Id, pools, slot.Side, written, tally, stop).ConfigureAwait(false);
        }

        if (tally.Refused > 0 || tally.Unknown > 0)
        {
            Log.RoundWithRefusals(logger, round.Sid, tally.Taken, tally.Refused, tally.Unknown, tally.Busy, tally.LastRefusal?.ToString() ?? "-");
        }

        Log.RoundPlayed(logger, round.Sid, tally.Taken, tally.Amount, tally.Counter, tai.ShownCount, xiu.ShownCount, tally.Skipped, tally.Declined);
        if (entries.Count > 0)
        {
            Log.BigEntries(logger, round.Sid, tally.Entered, entries.Count, tally.NoBigName, tally.PastCeiling);
        }
    }

    // The round's chunks and big entries in one line, in time order — a chunk first of two at the same time. An entry's step
    // carries no chunk (its slot is the default, never read).
    private static IEnumerable<(TimeSpan At, CrowdSlot Slot, CrowdBigEntry? Entry)> Timeline(IReadOnlyList<CrowdSlot> slots, IReadOnlyList<CrowdBigEntry> entries) =>
        slots.Select(slot => (slot.At, slot, (CrowdBigEntry?)null))
            .Concat(entries.Select(entry => (entry.At, default(CrowdSlot), (CrowdBigEntry?)entry)))
            .OrderBy(step => step.At);

    // A big entry (P7d): ONE share under a big name of its side that has not entered the round — none left, no entry —
    // through the bot bet budget as every chunk, written before its bet under the round's crowd lock, and only as planned: an
    // entry the loss ceiling has no room for is skipped, never made smaller. Then its bet, as every chunk's.
    private async Task EnterAsync(
        long roundId, CrowdPools pools, CrowdSettings settings, CrowdBigEntry entry, CrowdBigCast big, Tally tally, CancellationToken stop)
    {
        if (big.Next(entry.Side) is not { } name)
        {
            tally.NoBigName++;
            return;
        }

        if (!budget.TryTake(TaiXiuClassicGame.GameId))
        {
            tally.Skipped++;
            return;
        }

        var written = await store.WriteChunkAsync(
            roundId,
            pools,
            entry.Side,
            settings.CounterCap,
            standing => CrowdBigPlan.Shares(entry, name, standing, settings.CounterCap),
            time.GetUtcNow(),
            stop).ConfigureAwait(false);
        if (written is null)
        {
            tally.PastCeiling++;
            return;
        }

        big.Enter(name);
        tally.Entered++;
        // The big name calls its side only once its bet is in the round: never a call for a bet the round does not hold.
        if (await PlaceAsync(roundId, pools, entry.Side, written, tally, stop).ConfigureAwait(false))
        {
            chat.OnBigEntry(name, entry.Side, stop);
        }
    }

    // A written chunk's bet — a big entry's as any other's: by the pool of its side, under the chunk's own request id, the sum
    // of its shares. Never sent again whatever the answer — a chunk whose bet is not in the round is simply never shown.
    // Whether the round took it (a receipt).
    private async Task<bool> PlaceAsync(long roundId, CrowdPools pools, Side side, WrittenChunk written, Tally tally, CancellationToken stop)
    {
        var pool = pools.Of(side);
        var placed = await betWriter.PlaceAsync(roundId, new BetRequest(written.RequestId, pool.LoginId, pool.PlayerId, side, written.Amount))
            .WaitAsync(stop).ConfigureAwait(false);
        tally.Count(placed, written.Amount);
        return placed.Receipt is not null;
    }

    private async Task RefreshCastAsync(CancellationToken stop)
    {
        try
        {
            _pools = await store.ReadPoolsAsync(TaiXiuClassicGame.GameId, stop).ConfigureAwait(false);
            _identities = await store.ReadIdentitiesAsync(stop).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            // Keep what we have; try again next cycle.
            Log.CastFailed(logger, ex);
        }
    }

    private async Task KeepLoginsAsync(CrowdPools pools, CancellationToken stop)
    {
        try
        {
            // The pools bet through the live-session check as the bots do: their logins kept in use and alive (V018/V019).
            await BotLogins.KeepAsync(dataSource, [pools.Tai.PlayerId, pools.Xiu.PlayerId], time.GetUtcNow(), stop).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            Log.KeepFailed(logger, ex);
        }
    }

    private async Task RefillSafeAsync(CrowdPools pools, CrowdSettings settings, string cycle, CancellationToken stop)
    {
        try
        {
            // Enough for the largest round the settings allow: the peak base with its jitter, and the loss ceiling on top.
            var floor = (settings.PeakStake * (100 + settings.JitterPercent) / 100) + settings.CounterCap;
            var refilled = await fund.RefillAsync([pools.Tai.PlayerId, pools.Xiu.PlayerId], floor, 2 * floor, cycle, stop).ConfigureAwait(false);
            if (refilled > 0)
            {
                Log.Refilled(logger, refilled, 2 * floor);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host is stopping; the next lease-holder refills on its own cadence.
        }
        catch (Exception ex)
        {
            Log.RefillFailed(logger, ex);
        }
    }

    private sealed class Tally
    {
        public int Taken { get; private set; }

        public int Refused { get; private set; }

        public int Unknown { get; private set; }

        public int Busy { get; private set; }

        public long Amount { get; private set; }

        public long Counter { get; set; }

        public int Skipped { get; set; }

        public int Declined { get; set; }

        /// <summary>Big entries written; and those skipped for want of a big name left, or for want of room under the ceiling.</summary>
        public int Entered { get; set; }

        public int NoBigName { get; set; }

        public int PastCeiling { get; set; }

        public BetRefusal? LastRefusal { get; private set; }

        public void Count(BetPlacement placed, long amount)
        {
            if (placed.Receipt is not null)
            {
                Taken++;
                Amount += amount;
            }
            else if (placed.Refusal is { } refusal)
            {
                Refused++;
                LastRefusal = refusal;
            }
            else if (placed.MayBeTaken)
            {
                Unknown++;
            }
            else
            {
                Busy++;
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu crowd: round #{Sid} not played: the game has no two crowd pools with a live login (create-crowd-pools)")]
        public static partial void NoPools(ILogger logger, long sid);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Tài Xỉu crowd: round #{Sid}: {Taken} chunk(s) taken, {Amount} coins (leaning asked {Counter}), names Tài {Tai} / Xỉu {Xiu}; {Skipped} skipped by the budget, {Declined} with nothing to show")]
        public static partial void RoundPlayed(ILogger logger, long sid, int taken, long amount, long counter, int tai, int xiu, int skipped, int declined);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Tài Xỉu crowd: round #{Sid}: {Entered} of {Planned} big entr(ies) written; {NoName} found no big name left, {PastCeiling} had no room under the loss ceiling")]
        public static partial void BigEntries(ILogger logger, long sid, int entered, int planned, int noName, int pastCeiling);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu crowd: round #{Sid}: {Taken} chunk(s) taken, {Refused} refused, {Unknown} unknown, {Busy} busy (last refusal {Refusal})")]
        public static partial void RoundWithRefusals(ILogger logger, long sid, int taken, int refused, int unknown, int busy, string refusal);

        [LoggerMessage(Level = LogLevel.Error, Message = "Tài Xỉu crowd: round #{Sid} failed")]
        public static partial void RoundFailed(ILogger logger, Exception exception, long sid);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu crowd: could not read the pools and identities; keeping the ones in hand")]
        public static partial void CastFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu crowd: could not keep the pools' logins")]
        public static partial void KeepFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu crowd: topped up {Count} pool(s) to {To}")]
        public static partial void Refilled(ILogger logger, int count, long to);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu crowd: refill cycle could not start; retrying next cycle")]
        public static partial void RefillFailed(ILogger logger, Exception exception);
    }
}
