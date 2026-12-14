using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.LoadGen;

/// <summary>Tài Xỉu's part of a run (docs/THIET-KE-P5.md V16). No bet unless bets are asked for.</summary>
internal sealed record TaiXiuLoadOptions
{
    /// <summary>
    /// Bets sent per second of a round's betting window, on average; 0 sends none (the minigame sockets still watch the
    /// game). A round gets this × <see cref="BettingWindow"/> bets, however they are spread (<see cref="BunchLast"/>).
    /// </summary>
    public double BetsPerSecond { get; init; }

    /// <summary>
    /// Every Nth player bets, always on the same side (one side per player per round, the game's rule); the others never bet,
    /// so a lobby that logs in again must still show the gold of its first login (V13).
    /// </summary>
    public int BettorEvery { get; init; } = 10;

    /// <summary>How long after a round's 1002 bets are sent: inside its betting time (50 s in production), with room left.</summary>
    public TimeSpan BettingWindow { get; init; } = TimeSpan.FromSeconds(45);

    /// <summary>
    /// Zero: a round's bets are spread evenly over its window. Otherwise all of them are sent in the window's last stretch
    /// of this length — as players do, most of them late (docs/THIET-KE-P5.md §4.12: 300 bets a second in the last 15 s) —
    /// at <see cref="BetsPerSecond"/> × window ÷ this.
    /// </summary>
    public TimeSpan BunchLast { get; init; } = TimeSpan.Zero;

    /// <summary>
    /// The least time between two bets of one socket: what a player's hands take. A bet zeroes the amount typed
    /// (TaiXiuGameView.ts:327-347), so the next needs an amount again, then ĐẶT CƯỢC — two clicks at the least; and it is
    /// twice the time the host's budget of a socket earns a bet in (TaiXiuClassicCommands.Bets: 10 at once, then one every
    /// 500 ms), so no run is answered "too fast" for what it asked of one socket. A pick whose bettor bet more lately goes
    /// to the next that did not; with none, it is skipped, never owed. While few bettors are in — a ramp's first seconds —
    /// the run bets what they can, not what the rate says: V16 run 2 spread 300 bets a second over the 20 bettors its
    /// first second had logged in, 15 a second each, and 391 were refused.
    /// </summary>
    public TimeSpan BetInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Bets of one player waiting for their answer at most: one more waits for the next pick.</summary>
    public int MaxPendingPerBettor { get; init; } = 3;

    /// <summary>
    /// The share of a run's picks that may be skipped because their bettor already waited on its limit of bets before it is
    /// a problem (<c>taixiu.bet.skipped</c>). A pick meets three bets unanswered only when the host answers slower than the
    /// run bets: at V16's rates a bettor is picked once in ten seconds, and a host that answers within the 50 ms the design
    /// asks never has three waiting. One pick in a hundred skipped for it is far above that noise — and then the run sheds
    /// the very load it was asked to put, and its "sent" is no measure of it.
    /// </summary>
    public double SkippedForPendingShare { get; init; } = 0.01;

    /// <summary>
    /// A bet answered later than this is a problem when its answer comes (<c>taixiu.bet.late</c>); one still unanswered this
    /// long when the run's measured part ends is one too (<c>taixiu.bet.unanswered</c>). A lobby's balance refresh has the
    /// same patience (<c>lobby.refresh.unanswered</c>): the host gives a read of the database 5 s.
    /// </summary>
    public TimeSpan AnswerPatience { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// What the client does by itself around a round (TaiXiuGameView.ts:446, 561; TaiXiuMessageHandler.ts:94): it asks its
    /// lobby socket for its balance (cmd 310, GamePlayManager.ts:465-473) at every 1002, at every 1004, when it reveals the
    /// dice — <see cref="RevealDelay"/> after a 1003 — and after each bet taken, window open or not: three reads a round
    /// from every player online, in three bursts. On unless turned off; needs the minigame sockets.
    /// </summary>
    public bool RefreshMoney { get; init; } = true;

    /// <summary>The client's shake: it reveals the dice 6 s after their 1003 (TaiXiuGameView.ts:572-624).</summary>
    public TimeSpan RevealDelay { get; init; } = TimeSpan.FromSeconds(6);

    /// <summary>
    /// Chat lines written per second by the bettors' sockets, one socket at most every <see cref="ChatInterval"/>; 0 writes
    /// none. NOT every line comes back: the narrator tells live (1011, to every socket that watches the game) no more
    /// lines a second than the game's cap (TaiXiuNarrator.ChatLinesPerSecond, four), and a line over it may never be told
    /// live at all — what becomes of it is the narrator's to say (TaiXiuNarrator.ChatAsync). The run counts the 1011 it
    /// receives and expects none: nothing of it compares lines written with lines read.
    /// </summary>
    public double ChatPerSecond { get; init; }

    /// <summary>
    /// The host's budget of chat is a PLAYER's, over every socket it holds on the host: 2 lines at once, then one every
    /// 3 s (TaiXiuClassicCommands.Chat, PlayerBudgets). A player of the run writes from one socket, its minigame's: one line this
    /// far apart is within it. A socket's first line too comes this long after it logged in: by then it watches the game,
    /// as a player who writes does.
    /// </summary>
    public TimeSpan ChatInterval { get; init; } = TimeSpan.FromSeconds(3);

    public bool Enabled => BetsPerSecond > 0;

    /// <summary>From when in a round's window its bets are sent …</summary>
    public TimeSpan SendingFrom => BunchLast > TimeSpan.Zero ? BettingWindow - BunchLast : TimeSpan.Zero;

    /// <summary>… and how many a second from then on, so that the window gets <see cref="BetsPerSecond"/> × its length.</summary>
    public double SendingRate => BetsPerSecond * (BettingWindow / (BettingWindow - SendingFrom));

    public void Validate()
    {
        if (BetsPerSecond is < 0 or > 10_000 || BettorEvery < 1 || BettingWindow <= TimeSpan.Zero || MaxPendingPerBettor < 1
            || AnswerPatience <= TimeSpan.Zero || BetInterval < TimeSpan.Zero)
        {
            throw new ArgumentException(
                "Tài Xỉu: 0 to 10,000 bets a second, a bettor every 1 player or more, a positive window, pending limit and patience, no negative time between a socket's bets.");
        }

        if (BunchLast < TimeSpan.Zero || BunchLast > BettingWindow || SkippedForPendingShare is < 0 or > 1)
        {
            throw new ArgumentException("Tài Xỉu: bets are bunched in a last stretch no longer than the betting window; a share is 0 to 1.");
        }

        if (ChatPerSecond is < 0 or > 1_000 || ChatInterval <= TimeSpan.Zero || RevealDelay < TimeSpan.Zero)
        {
            throw new ArgumentException("Tài Xỉu: 0 to 1,000 chat lines a second, a positive interval between a socket's lines, no negative reveal delay.");
        }

        if (ChatPerSecond > 0 && !Enabled)
        {
            throw new ArgumentException("Tài Xỉu: the chat lines are written by the bettors' sockets: none without bets.");
        }
    }

    /// <summary>
    /// A bet's stake is one of <see cref="Stakes"/>: the least, twice it, … the most. Both are in the report's settings: a
    /// bet whose answer never reached the run is, if the host took it, a row of the database's between them (V16's verdict).
    /// </summary>
    public const long MinStake = 1_000;

    public const long MaxStake = 20_000;

    public const int Stakes = (int)(MaxStake / MinStake);

    /// <summary>The stake of a pick among <see cref="Stakes"/>, from 0.</summary>
    public static long Stake(int pick) => MinStake * (pick + 1);

    /// <summary>The text of the refusal of a bet sent after betting closed (E8-a): the one refusal a run expects.</summary>
    public const string BettingClosed = "Đã hết thời gian đặt cược.";

    /// <summary>The refusals of a chat line (E8-g): they answer no bet.</summary>
    public const string ChatTooFast = "Bạn gửi tin quá nhanh.";

    public const string ChatTooLong = "Tin nhắn tối đa 50 ký tự.";
}

/// <summary>
/// Tài Xỉu under load, as the clients load it. Every minigame socket watches the game (its 1005): the run reads each
/// snapshot — the round it joined — and measures how the narrator's frames reach every zone: the spread between the first
/// and each socket's arrival of a round's 1002 and of its 1003. Every player's lobby is asked for its balance when the
/// client would ask (<see cref="TaiXiuLoadOptions.RefreshMoney"/>). The bettors' sockets bet on the round they know, each
/// bet's answer timed (1000 taken, cmd 1 refused) in the order its socket sent them — the server answers a socket's bets
/// in order (Ordered, docs/THIET-KE-P5.md §4.10) — and write the chat lines asked for. The round is learned from the
/// frames alone, as a client learns it.
/// </summary>
internal sealed class TaiXiuLoad(TaiXiuLoadOptions options, bool miniGame, RunStats stats, CancellationToken stop)
{
    private readonly ConcurrentDictionary<int, Bettor> _bettors = new();
    private readonly ConcurrentDictionary<int, Lobby> _lobbies = new();
    private readonly ConcurrentDictionary<long, long> _firstNewRound = new();
    private readonly ConcurrentDictionary<long, long> _firstResult = new();
    private readonly bool _refresh = miniGame && options.RefreshMoney;

    /// <summary>How the notice of a refunded round begins (E8-i, TaiXiuMessages.Voided): it answers no bet.</summary>
    internal const string NoticePrefix = "Phiên #";

    /// <summary>cmd 310 REFRESH_MONEY on the lobby socket: [6,"Simms","channelPlugin",{cmd:310}] (GamePlayManager.ts:465-473).</summary>
    internal const long RefreshMoney = 310;

    // The newest round a 1002 or a snapshot named, and when it opened by what they said (Stopwatch timestamps).
    private long _sid;
    private long _openedAt;

    public bool IsBettor(int player) => options.Enabled && player % options.BettorEvery == 0;

    /// <summary>
    /// What a minigame socket of <paramref name="player"/> sees from its login on (<see cref="SimmsSocket.Observe"/>). A
    /// bettor's socket bets from now on, through this socket; one replaced (a reconnect) loses the bets it still waited for.
    /// </summary>
    public FrameObserver Watch(int player, SimmsSocket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        Bettor? bettor = null;
        if (IsBettor(player))
        {
            bettor = new Bettor(socket, player / options.BettorEvery % 2 == 0 ? TaiXiuClassicWire.Tai : TaiXiuClassicWire.Xiu);
            if (_bettors.TryGetValue(player, out var replaced))
            {
                stats.Current.TaiXiu.Lost(replaced.Abandon());
            }

            _bettors[player] = bettor;
        }

        var watcher = new Watcher(player, bettor);
        return (in ServerFrame frame) => Seen(in frame, watcher);
    }

    /// <summary>
    /// What a lobby socket of <paramref name="player"/> sees from its cmd 100 on: the answers to the balance refreshes this
    /// run sends on it. One replaced (a reconnect) takes the refreshes it still waited for with it.
    /// </summary>
    /// <param name="gold">
    /// The gold the player's first login showed, for a player that does not bet: it keeps it, so every cmd 310 of its
    /// lobby must show it. Null for a bettor, whose gold moves with its bets, and for a lobby whose login showed none.
    /// </param>
    public FrameObserver WatchLobby(int player, SimmsSocket socket, long? gold)
    {
        ArgumentNullException.ThrowIfNull(socket);
        if (!_refresh)
        {
            return static (in ServerFrame _) => { };
        }

        var lobby = new Lobby(socket);
        _lobbies[player] = lobby;
        return (in ServerFrame frame) =>
        {
            if (frame.Cmd != RefreshMoney)
            {
                return;
            }

            // The number before the clock: a refresh answered in time with another player's balance, or with none, was
            // "answered" — and the label showed it (review B-3).
            if (gold is { } own)
            {
                if (frame.Gold == own)
                {
                    stats.Current.TaiXiu.RefreshKept();
                }
                else
                {
                    stats.Current.Count(frame.Gold is null ? "refresh.balance.missing" : "refresh.balance.changed");
                }
            }

            // An answer or a push: either one puts the balance asked for on the label.
            if (lobby.Answered() is var (asked, since) && asked > 0)
            {
                stats.Current.TaiXiu.RefreshAnswered(asked, Stopwatch.GetElapsedTime(since));
            }
        };
    }

    /// <summary>
    /// The scheduler of the bets: an absolute schedule within each round, as the ramp's — a late tick sends what it owes at
    /// once — and an open one: each bet is sent on its own, never awaited here. Awaited, one socket slow to take a send held
    /// back every other bettor's bets: the generator sent less than asked, and timed only the bets it did send (coordinated
    /// omission). What a round owed before this loop knew of it, or with no bettor to send it — none in yet, or none that
    /// may bet again so soon (<see cref="TaiXiuLoadOptions.BetInterval"/>) — is never sent later.
    /// </summary>
    public async Task BetAsync()
    {
        if (!options.Enabled)
        {
            return;
        }

        long round = 0;
        long picked = 0;
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20), stop);
                var sid = Interlocked.Read(ref _sid);
                if (sid == 0)
                {
                    continue;
                }

                var into = Stopwatch.GetElapsedTime(Interlocked.Read(ref _openedAt));
                var due = into < options.BettingWindow && into > options.SendingFrom
                    ? (long)(options.SendingRate * (into - options.SendingFrom).TotalSeconds)
                    : -1;
                var bettors = _bettors.Values.ToArray();
                if (sid != round || bettors.Length == 0)
                {
                    // A round just learned of (joined half-way, by its snapshot), or nobody to bet yet: nothing is owed.
                    round = sid;
                    picked = Math.Max(due, 0);
                    continue;
                }

                for (; picked < due; picked++)
                {
                    var bettor = Rested(bettors, Random.Shared.Next(bettors.Length));
                    if (bettor is null || bettor.Socket.Ended)
                    {
                        // Every bettor bet too short a while ago — the bettors in are too few for the rate — or the
                        // pick's socket had ended.
                        stats.Current.TaiXiu.Skipped(pending: false);
                    }
                    else if (bettor.Pending >= options.MaxPendingPerBettor)
                    {
                        stats.Current.TaiXiu.Skipped(pending: true);
                    }
                    else
                    {
                        _ = SendAsync(bettor, sid);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The run is over.
        }
    }

    /// <summary>
    /// The bettor a pick fell on, if its last bet is <see cref="TaiXiuLoadOptions.BetInterval"/> old or older; else the
    /// next after it whose is — a pick is lost to the pace only when every bettor bet more lately; null then.
    /// </summary>
    private Bettor? Rested(Bettor[] bettors, int picked)
    {
        for (var step = 0; step < bettors.Length; step++)
        {
            var bettor = bettors[(picked + step) % bettors.Length];
            if (bettor.Rested(options.BetInterval))
            {
                return bettor;
            }
        }

        return null;
    }

    /// <summary>
    /// The scheduler of the chat lines: <see cref="TaiXiuLoadOptions.ChatPerSecond"/> over the whole run, each written by a
    /// bettor's socket that logged in, and wrote its last line, <see cref="TaiXiuLoadOptions.ChatInterval"/> ago or longer —
    /// the host's budget of its player; a pick that finds none is skipped, never owed.
    /// </summary>
    public async Task ChatAsync()
    {
        if (options.ChatPerSecond <= 0)
        {
            return;
        }

        var origin = Stopwatch.GetTimestamp();
        long owed = 0;
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20), stop);
                var due = (long)(options.ChatPerSecond * Stopwatch.GetElapsedTime(origin).TotalSeconds);
                var bettors = _bettors.Values.ToArray();
                for (; owed < due; owed++)
                {
                    var writer = bettors.Length == 0 ? null : bettors[Random.Shared.Next(bettors.Length)];
                    if (writer is null || writer.Socket.Ended || !writer.MayChat(options.ChatInterval))
                    {
                        stats.Current.TaiXiu.ChatSkipped();
                        continue;
                    }

                    _ = ChatAsync(writer, owed);
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The run is over.
        }
    }

    /// <summary>Bets sent and still unanswered for longer than <see cref="TaiXiuLoadOptions.AnswerPatience"/>.</summary>
    public long Overdue() => _bettors.Values.Sum(b => b.Overdue(options.AnswerPatience));

    /// <summary>Bets sent and not answered, however long ago: when the run ends, the ones nobody will hear of.</summary>
    public long Pending() => _bettors.Values.Sum(b => (long)b.Pending);

    /// <summary>
    /// Balance refreshes sent on a lobby still open and unanswered for longer than the patience; counted once (they wait no
    /// more).
    /// </summary>
    public long RefreshOverdue() => _lobbies.Values.Sum(l => l.Socket.Ended ? 0 : l.Overdue(options.AnswerPatience));

    /// <summary>One bet, on its own: never throws, so nothing it meets goes unobserved.</summary>
    private async Task SendAsync(Bettor bettor, long sid)
    {
        var amount = TaiXiuLoadOptions.Stake(Random.Shared.Next(TaiXiuLoadOptions.Stakes));
        var bet = new JsonArray(6, TaiXiuClassicWire.Zone, TaiXiuClassicWire.Plugin, new JsonObject
        {
            ["cmd"] = TaiXiuClassicWire.Bet,
            ["b"] = amount,
            ["aid"] = TaiXiuClassicWire.Asset,
            ["sid"] = sid,
            ["eid"] = bettor.Side,
        });
        bettor.Sending(amount);
        stats.Current.TaiXiu.Sent();
        try
        {
            await bettor.Socket.SendAsync(bet, stop);
        }
        catch (Exception ex) when (LoadRun.BrokeUnder(ex, stop) || stop.IsCancellationRequested)
        {
            // The socket broke under the send: its loop counts the end, and this bet, never answered, is lost with the others
            // the socket waited for when it is replaced — or overdue at the end of a run that does not reconnect. Or the run
            // is over.
        }
        catch (Exception ex)
        {
            // What no path expects is counted, a problem of the run: never hidden.
            stats.Current.Count("taixiu.bet.failed:" + ex.GetType().Name);
        }
    }

    /// <summary>One chat line: [6,"MiniGame","taixiuPlugin",{cmd:1011,mgs}] (TaiXiuChatView.ts:155-165). Never throws.</summary>
    private async Task ChatAsync(Bettor writer, long number)
    {
        var line = new JsonArray(6, TaiXiuClassicWire.Zone, TaiXiuClassicWire.Plugin, new JsonObject
        {
            ["cmd"] = TaiXiuClassicWire.Chat,
            ["mgs"] = "load " + number.ToString(CultureInfo.InvariantCulture),
        });
        stats.Current.TaiXiu.ChatSent();
        try
        {
            await writer.Socket.SendAsync(line, stop);
        }
        catch (Exception ex) when (LoadRun.BrokeUnder(ex, stop) || stop.IsCancellationRequested)
        {
            // Its socket's loop counts the end; or the run is over.
        }
        catch (Exception ex)
        {
            stats.Current.Count("taixiu.chat.failed:" + ex.GetType().Name);
        }
    }

    /// <summary>
    /// The client's CallRefreshMoney: cmd 310 on the player's lobby socket, if it has one open. Never awaited by the socket
    /// that caused it, never throws.
    /// </summary>
    private void Refresh(int player)
    {
        if (!_refresh || !_lobbies.TryGetValue(player, out var lobby) || lobby.Socket.Ended)
        {
            return;
        }

        var unanswered = lobby.Sending(options.AnswerPatience);
        if (unanswered > 0)
        {
            stats.Current.TaiXiu.RefreshUnanswered(unanswered);
        }

        stats.Current.TaiXiu.RefreshSent();
        _ = SendRefreshAsync(lobby);
    }

    private async Task SendRefreshAsync(Lobby lobby)
    {
        try
        {
            await lobby.Socket.SendAsync(new JsonArray(6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = RefreshMoney }), stop);
        }
        catch (Exception ex) when (LoadRun.BrokeUnder(ex, stop) || stop.IsCancellationRequested)
        {
            // Its socket's loop counts the end, and the refresh goes with the socket; or the run is over.
        }
        catch (Exception ex)
        {
            stats.Current.Count("lobby.refresh.failed:" + ex.GetType().Name);
        }
    }

    /// <summary>The client reveals the dice — and asks for its balance — <see cref="TaiXiuLoadOptions.RevealDelay"/> after their 1003.</summary>
    private async Task RevealAsync(int player)
    {
        try
        {
            await Task.Delay(options.RevealDelay, stop);
            Refresh(player);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The run is over.
        }
    }

    private void Seen(in ServerFrame frame, Watcher watcher)
    {
        var now = Stopwatch.GetTimestamp();
        var bettor = watcher.Bettor;
        switch (frame.Cmd)
        {
            case TaiXiuClassicWire.NewRound when frame.Sid is { } sid:
                if (_firstNewRound.TryAdd(sid, now))
                {
                    Interlocked.Exchange(ref _openedAt, now);
                    Interlocked.Exchange(ref _sid, sid);
                    stats.Current.TaiXiu.RoundOpened();
                }

                stats.Current.TaiXiu.NewRoundSpread.Record(Stopwatch.GetElapsedTime(_firstNewRound[sid], now));
                Refresh(watcher.Player);
                break;

            case TaiXiuClassicWire.Result:
                // A 1003 names no round: the newest a 1002 named (0 for the round a run starts in).
                var round = Interlocked.Read(ref _sid);
                var firstResult = _firstResult.GetOrAdd(round, now);
                stats.Current.TaiXiu.ResultSpread.Record(Stopwatch.GetElapsedTime(firstResult, now));
                if (_refresh)
                {
                    _ = RevealAsync(watcher.Player);
                }

                break;

            case TaiXiuClassicWire.Settlement:
                // Every client, with a bet in the round or not (TaiXiuGameView.ts:675 → :561).
                Refresh(watcher.Player);
                break;

            case TaiXiuClassicWire.Subscribe:
                Snapshot(in frame, watcher, now);
                break;

            case TaiXiuClassicWire.Chat:
                stats.Current.TaiXiu.ChatReceived();
                break;

            case TaiXiuClassicWire.Bet when bettor is not null:
                if (bettor.Answered() is { } taken)
                {
                    stats.Current.TaiXiu.Taken(Answered(taken, now), taken.Amount);
                    // TaiXiuMessageHandler.ts:94.
                    Refresh(watcher.Player);
                }

                break;

            case TaiXiuClassicWire.Error when bettor is not null:
                var message = frame.Message ?? "";
                if (message.StartsWith(NoticePrefix, StringComparison.Ordinal))
                {
                    // The notice of a round refunded (E8-i) answers no bet.
                    stats.Current.TaiXiu.Notice();
                }
                else if (message is TaiXiuLoadOptions.ChatTooFast or TaiXiuLoadOptions.ChatTooLong)
                {
                    // Nor does the refusal of a chat line: this run writes within the host's budget, so one is a problem.
                    stats.Current.TaiXiu.ChatRefused();
                    stats.Current.Count("taixiu.chat.refused");
                }
                else if (bettor.Answered() is { } refused)
                {
                    stats.Current.TaiXiu.Refused(ReasonOf(message), Answered(refused, now));
                }

                break;
        }
    }

    /// <summary>How long a bet waited for its answer; past the patience it is a problem now, not only at the run's end.</summary>
    private TimeSpan Answered(Waiting bet, long now)
    {
        var took = Stopwatch.GetElapsedTime(bet.SentAt, now);
        if (took > options.AnswerPatience)
        {
            stats.Current.Count("taixiu.bet.late");
        }

        return took;
    }

    /// <summary>
    /// A 1005 (TaiXiuMessageHandler.ts:59-85): the answer to the socket's subscription — or, later, what the narrator sends a
    /// zone that fell behind in place of the frames it missed. A round it shows taking bets is one to bet on from now: the
    /// run need not wait for the next 1002, as a player who joins half-way does not.
    /// </summary>
    private void Snapshot(in ServerFrame frame, Watcher watcher, long now)
    {
        stats.Current.TaiXiu.Snapshot(again: watcher.Snapshot());
        if (frame is { Sid: { } sid, Phase: (long)TaiXiuPhase.Betting, RemainingMilliseconds: { } left, BettingMilliseconds: { } betting }
            && sid > Interlocked.Read(ref _sid))
        {
            var openedAgo = TimeSpan.FromMilliseconds(Math.Clamp(betting - left, 0, betting));
            Interlocked.Exchange(ref _openedAt, now - (long)(openedAgo.TotalSeconds * Stopwatch.Frequency));
            Interlocked.Exchange(ref _sid, sid);
        }
    }

    /// <summary>
    /// A refusal by the words of the server (E8, docs/HOP-DONG-TAI-XIU.md §7; TaiXiuMessages, which a test holds these
    /// copies to).
    /// </summary>
    internal static string ReasonOf(string message) => message switch
    {
        TaiXiuLoadOptions.BettingClosed => "closed",
        "Thao tác quá nhanh, vui lòng thử lại." => "too-fast",
        "Hệ thống đang bận, vui lòng thử lại." => "busy",
        "Số dư không đủ." => "funds",
        "Mỗi phiên chỉ được đặt một cửa." => "other-side",
        "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại." => "session-ended",
        _ when message.StartsWith("Mức cược tối thiểu", StringComparison.Ordinal) => "below-minimum",
        _ => "other",
    };

    /// <summary>A bet waiting for its answer: when it was sent (a Stopwatch timestamp) and how much.</summary>
    private readonly record struct Waiting(long SentAt, long Amount);

    /// <summary>A minigame socket watching the game: whose it is, its bettor if it bets, and the snapshots it was sent.</summary>
    private sealed class Watcher(int player, Bettor? bettor)
    {
        private int _snapshots;

        public int Player { get; } = player;

        public Bettor? Bettor { get; } = bettor;

        /// <summary>Counts a snapshot; true when it is not the socket's first — the one its subscription asked for.</summary>
        public bool Snapshot() => Interlocked.Increment(ref _snapshots) > 1;
    }

    /// <summary>A bettor's socket and its bets still waiting, in the order sent.</summary>
    private sealed class Bettor(SimmsSocket socket, int side)
    {
        private readonly ConcurrentQueue<Waiting> _waiting = new();
        private int _abandoned;

        // When it wrote its last chat line; before its first, when it logged in.
        private long _chattedAt = Stopwatch.GetTimestamp();

        // When it sent its last bet (the scheduler's loop alone reads and writes it); 0 before its first.
        private long _betAt;

        public SimmsSocket Socket { get; } = socket;

        /// <summary><c>eid</c>: 1 Tài, 2 Xỉu.</summary>
        public int Side { get; } = side;

        public int Pending => _waiting.Count;

        /// <summary>Queued BEFORE the send: its answer may come back before the send returns.</summary>
        public void Sending(long amount)
        {
            var now = Stopwatch.GetTimestamp();
            _betAt = now;
            _waiting.Enqueue(new Waiting(now, amount));
        }

        /// <summary>The oldest bet waiting, now answered; null if none waited.</summary>
        public Waiting? Answered() => Volatile.Read(ref _abandoned) == 0 && _waiting.TryDequeue(out var bet) ? bet : null;

        /// <summary>The socket was replaced: its bets still waiting never get an answer. How many.</summary>
        public long Abandon()
        {
            Interlocked.Exchange(ref _abandoned, 1);
            long lost = 0;
            while (_waiting.TryDequeue(out _))
            {
                lost++;
            }

            return lost;
        }

        public long Overdue(TimeSpan patience) => _waiting.Count(bet => Stopwatch.GetElapsedTime(bet.SentAt) > patience);

        /// <summary>True when this socket has not bet yet, or sent its last bet <paramref name="interval"/> ago or longer.</summary>
        public bool Rested(TimeSpan interval) => _betAt == 0 || Stopwatch.GetElapsedTime(_betAt) >= interval;

        /// <summary>
        /// True, and the line's moment kept, when this socket logged in and wrote its last chat line
        /// <paramref name="interval"/> ago or longer.
        /// </summary>
        public bool MayChat(TimeSpan interval)
        {
            var now = Stopwatch.GetTimestamp();
            var last = Interlocked.Read(ref _chattedAt);
            return Stopwatch.GetElapsedTime(last, now) >= interval && Interlocked.CompareExchange(ref _chattedAt, now, last) == last;
        }
    }

    /// <summary>
    /// A lobby socket and the balance refreshes it waits for. The host folds refreshes that wait together into one answer,
    /// and pushes the same frame when the ledger moves: the first cmd 310 after a refresh answers every one waiting, timed
    /// from the oldest.
    /// </summary>
    private sealed class Lobby(SimmsSocket socket)
    {
        private readonly Lock _lock = new();
        private long _oldest;
        private int _waiting;

        public SimmsSocket Socket { get; } = socket;

        /// <summary>One more refresh sent; returns how many, waiting past the patience, are given up as unanswered.</summary>
        public int Sending(TimeSpan patience)
        {
            lock (_lock)
            {
                var unanswered = GiveUp(patience);
                if (_waiting++ == 0)
                {
                    _oldest = Stopwatch.GetTimestamp();
                }

                return unanswered;
            }
        }

        /// <summary>A cmd 310 arrived: how many refreshes it answers, and since when the oldest waited.</summary>
        public (int Asked, long Since) Answered()
        {
            lock (_lock)
            {
                var answered = (_waiting, _oldest);
                _waiting = 0;
                return answered;
            }
        }

        public int Overdue(TimeSpan patience)
        {
            lock (_lock)
            {
                return GiveUp(patience);
            }
        }

        private int GiveUp(TimeSpan patience)
        {
            if (_waiting == 0 || Stopwatch.GetElapsedTime(_oldest) <= patience)
            {
                return 0;
            }

            var unanswered = _waiting;
            _waiting = 0;
            return unanswered;
        }
    }
}
