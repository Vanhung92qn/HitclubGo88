using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Games.TienLen;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.Lieng;
using Platform.GameHost.Games.MauBinh;
using Platform.GameHost.Games.Phom;
using Platform.GameHost.Games.Poker;
using Platform.GameHost.Games.SamLoc;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol;
using Platform.Protocol.Lieng;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Phom;
using Platform.Protocol.Poker;
using Platform.Protocol.SamLoc;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using LiengRules = Games.Lieng;
using MauBinhRules = Games.MauBinh;
using PhomRules = Games.Phom;
using PokerRules = Games.Poker;
using SamLocRules = Games.SamLoc;
using SamLocFoursOnly = Games.SamLoc.FoursOnly.FoursOnlyRules;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// The card-game bots at a REAL table (docs/THIET-KE-BOT-GAME-BAI.md §4.2, §8): a game, its table actor and the rooms the
/// sockets join through, over the fake store and a clock the test moves. A person sits down; the director seats bots beside
/// them, one at a time, after a pause; each says "ready"; the person — the owner — starts; every bot plays its turns with
/// moves the table takes (and at Sâm answers "Báo Sâm?"); the round ends and settles with no coin made or lost; and the bots,
/// their one round played, leave.
/// </summary>
public sealed partial class CardBotTableTests
{
    private const long Person = 1001;
    private static readonly long[] Bots = [2001, 2002, 2003];

    // The rules of Sunwin's Tiến Lên tables here, as its bots are handed them (TienLenBotGame).
    private static readonly TienLenRules TienLenLightBombs = TienLenVariants.Of(global::Games.TienLen.TienLenVariants.LightBombsGameId).OtherRounds;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <param name="skill">2 the baseline · 3 the expert, its moves weighed over deals of what its seat has not seen — both fed
    /// by the real frames through the bot's own reader.</param>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Bots_sit_by_a_person_play_a_round_the_table_takes_keep_the_books_whole_and_leave_once_played(short skill)
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, skill);

        // One at a time, after a person's pause, three bots sit down and say "ready".
        await world.RunAsync(director, person: null, () => world.Seated(tableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots seated and ready");

        // The person — the owner, played by a scripted client — starts, and the round is played out.
        var client = new TienLenBotPlayer(Person, TienLenLightBombs, new NoviceBrain(TienLenLightBombs), new CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(TienLenWire.Finish), "the round's result");

        // A win at the deal ends the round with ONE 252 — no 250, no move — one deal in a hundred or so.
        if (!InstantWin(person.Watch))
        {
            Assert.Contains(TienLenWire.Deal, Commands(person.Watch));
            var botPlays = MovesIn(person.Watch, TienLenWire.Move).Where(move => Bots.Contains(move.Player) && move.Played).Select(move => move.Player).Distinct().ToList();
            Assert.NotEmpty(botPlays);
        }

        Assert.Empty(world.Log.Errors);
        Assert.Equal(coins, world.Store.Total);

        // Their one round played, the bots leave the table to the person.
        await world.RunAsync(director, person: null, () => !world.Seated(tableId).Any(Bots.Contains), "the bots gone");
        Assert.All(world.Store.Rounds, round => Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(round)));
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// The test's clock moves only at rest (<see cref="World.AtRest"/>): a bot whose join waits for its seat's row to be written —
    /// at its table and asleep on no clock — keeps the world from rest however long it waits; once written, the bot sits down
    /// and sleeps, and the world is at rest.
    /// </summary>
    [Fact]
    public async Task The_world_is_not_at_rest_while_a_bot_waits_for_its_seat_to_be_written()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4);
        var person = await world.JoinAsync(Person);
        world.FundBots(1);
        var director = world.Director(botsPerTable: 1, reserve: 1);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        world.Store.SeatGate = gate;

        // The director plans a bot for the person's table, and seats it a person's pause later: its join waits at the gate.
        while (director.Seats.Count == 0)
        {
            await world.AtRestAsync("a bot planned");
            await director.TickAsync(Ct);
            world.Time.Advance(CardBotDirector.Tick);
        }

        await world.Store.SeatArrived.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        for (var look = 0; look < 50; look++)
        {
            Assert.False(world.AtRest(), "At rest while a bot waits for its seat to be written: the clock would move under its join.");
            await Task.Delay(2, Ct);
        }

        world.Store.SeatGate = null;
        gate.SetResult();
        await world.AtRestAsync("the bot seated");
        Assert.Contains(Bots[0], world.Seated(person.Binding.TableId));
    }

    /// <summary>
    /// The test's clock moves only at rest (<see cref="World.AtRest"/>): a bot that wakes between the look at the tables and the
    /// second look at the seats — a frame told, its loop run, asleep again — may have set its table to work by then. The world
    /// is not at rest, though every table is idle again and every seat sleeps (seen: a table that wrote to a watch a test read).
    /// </summary>
    [Fact]
    public async Task The_world_is_not_at_rest_when_a_bot_woke_between_the_look_at_the_tables_and_the_look_at_the_seats()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        world.FundBots(1);
        var director = world.Director(botsPerTable: 1, reserve: 1);
        await world.RunAsync(director, person: null, () => world.Seated(tableId).Contains(Bots[0]), "a bot seated");
        var guest = await world.JoinTableAsync(Person + 1, tableId);
        await world.AtRestAsync("the guest seated");
        var seat = Assert.Single(director.Seats);
        Assert.True(world.AtRest());

        var before = seat.Asleep;
        CardBotSeat.Sleep? after = null;
        var atRest = world.AtRest(afterTables: () =>
        {
            // The guest says "ready": the table tells everybody, and the bot wakes, reads it, and goes back to sleep.
            world.Rooms.Command(guest.Binding, TableWire.Ready, (JsonObject)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(new JsonObject { ["cmd"] = TableWire.Ready }))!);
            Assert.True(SpinWait.SpinUntil(() => seat.Asleep is { } again && again.Number > before!.Number && seat.QueuedFrames == 0 && world.TablesIdle(), TimeSpan.FromSeconds(15)), "The bot never woke and slept again.");
            after = seat.Asleep;
        });

        Assert.Contains(world.Seated(tableId), player => player == Person + 1);
        Assert.False(atRest, $"At rest though the bot woke from sleep {before?.Number} and slept again ({after?.Number}) between the two looks at the seats.");
        await world.AtRestAsync("the bot asleep again");
    }

    /// <summary>
    /// A round won at the deal — one 252, no 250 before it — is a round the bots at a person's table played: their one round
    /// played, they leave the table to the person (red before: the bots never saw a deal, counted no round, and sat on; one
    /// deal in a hundred or so, "Never: the bots gone").
    /// </summary>
    [Fact]
    public async Task Bots_at_a_persons_table_leave_once_they_played_a_round_won_at_the_deal()
    {
        var levers = new WinAtTheDeal(Person);
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4, dealer: new TableDealer(levers, NullLogger.Instance));
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var director = world.Director(botsPerTable: 3);
        await world.RunAsync(director, person: null, () => world.Seated(tableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots seated and ready");
        var client = new TienLenBotPlayer(Person, TienLenLightBombs, new NoviceBrain(TienLenLightBombs), new CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(TienLenWire.Finish), "the round's result");
        Assert.Equal(1, levers.Used);
        Assert.True(InstantWin(person.Watch), "The round was not won at the deal.");

        await world.RunAsync(director, person: null, () => !world.Seated(tableId).Any(Bots.Contains), "the bots gone");
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// A round staged for a person (part E) and won at the deal among bots alone is no round played at a person's table: it
    /// counts for no seat (CardBotSeat.RoundsPlayed), as a round of bots alone that is played out counts for none.
    /// </summary>
    [Fact]
    public async Task A_staged_round_won_at_the_deal_among_bots_alone_counts_for_no_seat()
    {
        var levers = new WinAtTheDeal();
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4, dealer: new TableDealer(levers, NullLogger.Instance));
        world.FundBots(40);
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);
        await world.RunAsync(director, person: null, () => world.Store.Rounds.Any(round => world.Store.StatusOf(round) == CardRoundStatus.Settled), "a staged round settled");
        Assert.Equal(1, levers.Used);

        Assert.NotEmpty(director.Seats);
        Assert.All(director.Seats, seat => Assert.Equal(0, seat.RoundsPlayed));
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// A staged round won at the deal spends the table's permit with no bot ever in a round, its window from the director still open
    /// (found on production 2026-11-01: ten refused starts in four hours, one deal in a hundred or so; and a test red now and then).
    /// Bots go by the table's own word: with no permit there they say nothing, and the table refuses them nothing.
    /// </summary>
    [Fact]
    public async Task Bots_whose_table_has_no_permit_left_start_nothing_whatever_the_director_let_them()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4);
        world.FundBots(40);
        var staging = new PermitGone(world.Directory);
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100, staging: staging);
        await world.RunAsync(director, person: null, () => staging.Granted > 0, "a round staged");
        await world.RunFor(director, TimeSpan.FromSeconds(30));

        Assert.Empty(world.Store.Rounds);
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// The admin's set hand, once (docs/THIET-KE-CAN-THIEP-GAME-BAI.md): Tiến Lên's named hand "instant_win" to <paramref name="player"/> —
    /// or, with none named, to the first seat of the first deal.
    /// </summary>
    private sealed class WinAtTheDeal(long? player = null) : IDealLevers
    {
        private int _used;

        public int Used => Volatile.Read(ref _used);

        public DealSteer? SteerFor(int gameId, ImmutableArray<DealtSeat> seats) =>
            Volatile.Read(ref _used) == 0 && !seats.IsEmpty && (player ?? seats[0].PlayerId) is var to && seats.Any(seat => seat.PlayerId == to)
                ? new DealSteer(0, [.. seats.Select(_ => 0)], new SetHand(1, to, SetHandKind.Named, TienLenGame.InstantWinHand))
                : null;

        public void Steered(DealSteered steered) => Interlocked.Exchange(ref _used, 1);

        public Task RunAsync(CancellationToken stop) => Task.CompletedTask;
    }

    /// <summary>A table's real permit, as the bots would find it after a round won at the deal: gone.</summary>
    private sealed class PermitGone(ITableStaging real) : ITableStaging
    {
        public int Granted { get; private set; }

        public async ValueTask<bool> StageAsync(long tableId, CancellationToken cancellationToken)
        {
            var granted = await real.StageAsync(tableId, cancellationToken);
            Granted += granted ? 1 : 0;
            return granted;
        }

        public ValueTask<bool> HoldAsync(long tableId, int place, long playerId, CancellationToken cancellationToken) => real.HoldAsync(tableId, place, playerId, cancellationToken);

        public bool IsHeld(long tableId) => real.IsHeld(tableId);

        public bool IsPermitted(long tableId) => false;
    }

    /// <summary>
    /// The owner 2026-11-01: "thỉnh thoảng lên 5-6 bot". More bots than a table is let hold take a second table — each as full as a
    /// table is let be, a place left for a person; and it gives way again once the pool's number falls.
    /// </summary>
    [Fact]
    public async Task A_pool_of_five_bots_takes_two_tables_a_place_left_at_each_and_the_second_gives_way_when_the_number_falls()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4);
        world.FundBots(40);
        world.PoolHolds = 5;
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);
        List<TableLook> OfFour() => [.. world.Tables().Where(table => table.Places == 4 && table.Glance.Seated.Length > 0)];
        await world.RunAsync(director, person: null, () => OfFour().Sum(table => table.Glance.Seated.Length) == 5, "five bots seated");

        Assert.Equal([2, 3], OfFour().Select(table => table.Glance.Seated.Length).Order());
        Assert.All(OfFour(), table => Assert.True(table.Glance.Free >= 1, "A table no person sits at has no place left for one."));

        world.PoolHolds = 2;
        await world.RunAsync(director, person: null, () => OfFour().Count == 1 && OfFour()[0].Glance.Seated.Length == 2, "the pool down to two bots at one table");
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// The list opens at the tables of two, and a table of two holds one bot and a person: a tile there says two or three by two or
    /// three bots at a table each, every one waiting to be played against (the owner 2026-11-01: "room nào cũng có 1 bot").
    /// </summary>
    [Fact]
    public async Task At_tables_of_two_each_bot_waits_at_its_own_and_a_person_sits_with_one_of_them()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 2);
        world.FundBots(40);
        world.PoolHolds = 3;
        var director = world.Director(botsPerTable: 1, listPeak: 40, reserve: 40, onlyStake: 100);
        List<TableLook> OfTwo() => [.. world.Tables().Where(table => table.Places == 2 && table.Glance.Seated.Length > 0)];
        await world.RunAsync(director, person: null, () => OfTwo().Sum(table => table.Glance.Seated.Length) == 3, "three bots seated");

        Assert.Equal(3, OfTwo().Count);
        Assert.All(OfTwo(), table => Assert.Equal((1, 1), (table.Glance.Seated.Length, table.Glance.Free)));

        var person = await world.JoinAsync(Person);
        Assert.Equal(2, world.Directory.Find(person.Binding.TableId)!.Glance.Seated.Length);
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// The owner 2026-11-01: "chưa gì bot đã đánh liền không có suy nghĩ". A bot's clock over its first move starts when its page has
    /// shown the deal, not when the deal was told it: no bot moves while a person's cards are still landing.
    /// </summary>
    [Fact]
    public async Task No_bot_moves_before_a_page_has_shown_the_deal()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new InstantBots(), seats: 4);
        var person = await world.JoinAsync(Person);
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var director = world.Director(botsPerTable: 3, 3, rounds: 30);
        await world.RunAsync(director, person: null, () => world.Seated(person.Binding.TableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots seated and ready");

        // Rounds whose first turn is a bot's: what the person's own turn would put between the deal and a bot's move is not the bot's doing.
        var client = new TienLenBotPlayer(Person, TienLenLightBombs, new NoviceBrain(TienLenLightBombs), new CryptoShuffleSource());
        var deals = 0;
        var dealtAt = default(DateTimeOffset);
        var botFirst = false;
        var firstMoves = new List<TimeSpan>();
        await world.RunAsync(
            director,
            (person, client),
            () =>
            {
                var told = person.Watch.Of(TienLenWire.Deal);
                if (told.Count > deals)
                {
                    deals = told.Count;
                    dealtAt = world.Time.GetUtcNow();
                    botFirst = told[^1]["tP"] is JsonObject first && long.TryParse((string?)first["uid"], out var uid) && Bots.Contains(uid);
                }

                if (botFirst && MovedSinceTheDeal(person.Watch))
                {
                    firstMoves.Add(world.Time.GetUtcNow() - dealtAt);
                    botFirst = false;
                }

                return firstMoves.Count == 3;
            },
            "three rounds' first moves, each a bot's");

        Assert.True(firstMoves.Min() >= TienLenClock.DealAnimation, $"Bots moved {string.Join(", ", firstMoves)} after the deal, a page showing the deal for {TienLenClock.DealAnimation}.");
        Assert.Empty(world.Log.Errors);
    }

    // Read from the frames, not by counting at the look: a move told in the same step of the clock as its deal is a move at once.
    private static bool MovedSinceTheDeal(RecordingWatch watch) =>
        Commands(watch).Reverse().TakeWhile(command => command != TienLenWire.Deal).Contains(TienLenWire.Move);

    /// <summary>
    /// Tiến Lên's bots with a brain that decides at once. A search's real time runs against a clock that moves fifty times as fast
    /// here: 100 ms of it, in a Debug build, is five seconds of the clock, which hid the seat's own wait altogether (mutation T1, 2026-11-01).
    /// </summary>
    private sealed class InstantBots : ICardBotGame
    {
        public int GameId => TienLenWire.GameId;

        public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

        public TimeSpan DealAnimation => TienLenClock.DealAnimation;

        public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) => new TienLenBotPlayer(playerId, TienLenLightBombs, new NoviceBrain(TienLenLightBombs), new CryptoShuffleSource());
    }

    /// <summary>
    /// "Báo Sâm?" has a clock of its own, far shorter than a turn: a bar of 8.8 s after the deal's animation. A bot that waits for its
    /// page, looks at its hand and thinks as long as the admin lets it still answers while the bar runs: late, the table has gone on
    /// without it, and a Sâm it meant to declare is lost.
    /// </summary>
    [Fact]
    public async Task The_slowest_bot_answers_bao_sam_while_the_bar_still_runs()
    {
        await using var world = await World.StartAsync(new SamLocGame(global::Games.SamLoc.SamLocVariants.FoursOnlyGameId, TableWireKind.Sunwin), new InstantSamBots(), seats: 5);
        var person = await world.JoinAsync(Person);
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var director = world.Director(botsPerTable: 3, 3, rounds: 30, think: 12_000);
        await world.RunAsync(director, person: null, () => world.Seated(person.Binding.TableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots seated and ready");

        var client = new SamLocBotPlayer(Person, SamLocFoursOnly.Rules, new SamLocRules.NoviceBrain(SamLocFoursOnly.Rules), new SamLocRules.CryptoShuffleSource());
        var deals = 0;
        var dealtAt = default(DateTimeOffset);
        TimeSpan? asked = null;
        await world.RunAsync(
            director,
            (person, client),
            () =>
            {
                var told = person.Watch.Of(SamLocWire.Deal);
                if (told.Count > deals)
                {
                    deals = told.Count;
                    dealtAt = world.Time.GetUtcNow();
                }

                if (deals > 0 && PlayOpenedSinceTheDeal(person.Watch))
                {
                    asked = world.Time.GetUtcNow() - dealtAt;
                }

                return asked is not null;
            },
            "the play opened after the asking");

        Assert.True(asked < SamLocClock.DealAnimation + SamLocClock.DeclareBar, $"The asking ended {asked} after the deal: the bots did not answer while the bar ran.");
        Assert.Empty(world.Log.Errors);
    }

    private static bool PlayOpenedSinceTheDeal(RecordingWatch watch) =>
        Payloads(watch).Reverse().TakeWhile(payload => payload["cmd"]?.GetValue<long>() != SamLocWire.Deal).Any(payload => payload["cmd"]?.GetValue<long>() == SamLocWire.Turn && payload["fP"] is null);

    /// <summary>Sâm's bots with a brain that decides at once: see <see cref="InstantBots"/>.</summary>
    private sealed class InstantSamBots : ICardBotGame
    {
        public int GameId => SamLocWire.GameId;

        public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

        public TimeSpan DealAnimation => SamLocClock.DealAnimation;

        public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) => new SamLocBotPlayer(playerId, SamLocFoursOnly.Rules, new SamLocRules.NoviceBrain(SamLocFoursOnly.Rules), new SamLocRules.CryptoShuffleSource());
    }

    /// <summary>
    /// The steps of a Phỏm turn, a draw or an eat, what it lays and sends, a throw, share one clock of 21 s. However long a bot takes over
    /// each (here the most a game lets a step take, 12 s), its turn ends while the bar still runs: past it the table moves for the
    /// bot, and a machine's move is the plainest sign of a seat nobody sits behind.
    /// </summary>
    [Fact]
    public async Task A_phom_turn_of_several_steps_ends_while_the_bar_still_runs()
    {
        await using var world = await World.StartAsync(new PhomGame(global::Games.Phom.PhomVariants.FlatEatsGameId, TableWireKind.Sunwin), new InstantPhomBots(), seats: 4);
        var person = await world.JoinAsync(Person);
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var director = world.Director(botsPerTable: 3, 3, rounds: 30, think: 12_000);
        await world.RunAsync(director, person: null, () => world.Seated(person.Binding.TableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots seated and ready");

        // Every turn has its own clock: a bot does not hurry through one because the one before ran long.
        var client = new PhomBotPlayer(Person, PhomRules.FlatEats.FlatEatsRules.Rules, new PhomRules.NoviceBrain(), new PhomRules.CryptoShuffleSource());
        var throws = 0;
        var lastThrow = default(DateTimeOffset);
        var gaps = new List<TimeSpan>();
        await world.RunAsync(
            director,
            (person, client),
            () =>
            {
                var thrown = Payloads(person.Watch).Where(payload => payload["cmd"]?.GetValue<long>() == PhomWire.Turn && payload["fP"] is JsonObject).ToList();
                if (thrown.Count > throws)
                {
                    if (throws > 0 && PlayerOf(thrown[^1]["fP"]!["uid"]!) != Person)
                    {
                        gaps.Add(world.Time.GetUtcNow() - lastThrow);
                    }

                    throws = thrown.Count;
                    lastThrow = world.Time.GetUtcNow();
                }

                return world.Store.Calls.Any(call => call.What == "settle");
            },
            "a round settled");

        Assert.All(SettledSeats(world, world.Store.Calls.First(call => call.What == "settle").RoundId), seat => Assert.Equal(0, seat.MachineTurns));
        Assert.NotEmpty(gaps);
        Assert.All(gaps, gap => Assert.True(gap >= TimeSpan.FromSeconds(11), $"A bot threw {gap} after the throw before it, its turns taking 12 s and more."));
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// A Phỏm round staged for a person and held (part E): the person who comes finds the bar full again, and the bots take a person's
    /// while over every step left, not the hurry of a turn whose time ran out while it was held.
    /// </summary>
    [Fact]
    public async Task A_phom_turn_held_for_a_person_starts_over_when_the_person_sits_down()
    {
        const int Think = 3_000;
        await using var world = await World.StartAsync(new PhomGame(global::Games.Phom.PhomVariants.FlatEatsGameId, TableWireKind.Sunwin), new InstantPhomBots(), seats: 4, new HeldDraw(0));
        world.FundBots(40);
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100, think: Think);
        await world.RunAsync(director, person: null, () => world.Tables().Any(table => table.Glance.Held), "a round held for a person");
        var held = Assert.Single(world.Tables(), table => table.Glance.Held);
        var staged = RoundAt(world, held.TableId);

        // Held longer than a turn's own time.
        await world.RunFor(director, TimeSpan.FromSeconds(30));
        Assert.True(world.Directory.Find(held.TableId)!.Glance.Held);

        var person = await world.JoinAsync(Person);
        Assert.Equal(held.TableId, person.Binding.TableId);
        var last = world.Time.GetUtcNow();
        var seen = 0;
        var gaps = new List<TimeSpan>();
        await world.RunAsync(
            director,
            person: null,
            () =>
            {
                var steps = Commands(person.Watch).Count(command => command is PhomWire.Draw or PhomWire.Eat or PhomWire.Lay or PhomWire.Send or PhomWire.Turn);
                if (steps > seen)
                {
                    seen = steps;
                    gaps.Add(world.Time.GetUtcNow() - last);
                    last = world.Time.GetUtcNow();
                }

                return world.Store.StatusOf(staged) == CardRoundStatus.Settled;
            },
            "the held round played out");

        Assert.NotEmpty(gaps);
        Assert.All(gaps, gap => Assert.True(gap >= TimeSpan.FromMilliseconds(Think - 500), $"A step of the held round went {gap} after the one before it: {string.Join(", ", gaps)}."));
        Assert.All(SettledSeats(world, staged), seat => Assert.Equal(0, seat.MachineTurns));
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>Phỏm's bots with a brain that decides at once: see <see cref="InstantBots"/>.</summary>
    private sealed class InstantPhomBots : ICardBotGame
    {
        public int GameId => PhomWire.GameId;

        public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

        public TimeSpan DealAnimation => TimeSpan.FromMilliseconds(2_500);

        public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) => new PhomBotPlayer(playerId, PhomRules.FlatEats.FlatEatsRules.Rules, new PhomRules.NoviceBrain(), new PhomRules.CryptoShuffleSource());
    }

    /// <summary>
    /// The person — the owner — leaves between two rounds, the bots ready for the next: the table passes to a bot, and no round
    /// of bots alone begins (production round 1540, 2026-10-29: a bot made the owner started 0.5 s after the person left). The
    /// bots' own frames keep them quiet — no start, so no refusal either — and they stay where they sit, waiting for a person
    /// (docs/THIET-KE-BOT-GAME-BAI.md §4.7): nothing but the director makes a bot leave.
    /// </summary>
    [Fact]
    public async Task When_the_person_leaves_between_rounds_no_round_of_bots_alone_begins_and_the_bots_stay_to_wait_for_a_person()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var director = world.Director(botsPerTable: 3, rounds: 5);
        await world.RunAsync(director, person: null, () => world.Seated(tableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots seated and ready");
        var client = new TienLenBotPlayer(Person, TienLenLightBombs, new NoviceBrain(TienLenLightBombs), new CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(TienLenWire.Finish), "the round's result");

        var afterResult = person.Watch.Frames.Count;
        await world.RunAsync(director, person: null, () => ReadyFrom(person.Watch, afterResult).Where(Bots.Contains).Distinct().Count() == 3, "the bots ready for the next round");
        Assert.Equal(RoomLeave.Left, await world.LeaveAsync(Person, person.Binding));

        var left = world.Time.GetUtcNow();
        await world.RunAsync(director: null, person: null, () => world.Time.GetUtcNow() > left + TimeSpan.FromMinutes(2), "two minutes");
        Assert.Single(world.Store.Rounds);
        Assert.Equal(3, world.Seated(tableId).Count(Bots.Contains));
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// A pool the bots are on at holds the bots the presence names for it, at ONE table with a place left for a person, so that
    /// its tile shows who a person sits down with (docs/THIET-KE-BOT-GAME-BAI.md §4.7, §4.9; the owner 2026-10-29: "hiển thị bao
    /// nhiêu thì bot ngồi chờ sẵn bấy nhiêu"; 2026-10-31: "bàn hiện 3 người mà vào cũng chỉ có 1 người"); and they wait: minutes of
    /// the clock deal no round there but the one a pool of tables of four stages for a person (part E).
    /// </summary>
    [Fact]
    public async Task The_bots_of_a_pool_wait_at_one_table_with_a_place_left_for_a_person_and_deal_no_round_but_one_staged_for_a_person()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4);
        world.FundBots(40);
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);

        // The stake of 100 only, at the hour its table of four is at its fullest: three bots there, one at the table of two.
        await world.RunFor(director, TimeSpan.FromMinutes(5));

        var tables = world.Tables();
        Assert.Equal(3, Assert.Single(tables, table => table.Places == 4).Glance.Seated.Length);
        Assert.Single(Assert.Single(tables, table => table.Places == 2).Glance.Seated);
        Assert.All(tables.SelectMany(table => table.Glance.Seated), player => Assert.Contains(player, World.Reserve(40)));

        // No round but what the pool of tables of four stages for a person (part E).
        Assert.DoesNotContain(tables, table => table.Places == 2 && table.Glance.InPlay);
        Assert.Empty(world.Log.Errors);
    }

    [Fact]
    public async Task A_pool_the_admin_sets_to_none_empties_a_few_bots_a_look_and_no_bot_sits_down_there_again()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4);
        world.FundBots(40);
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);
        await world.RunFor(director, TimeSpan.FromMinutes(2));
        Assert.NotEmpty(world.Tables());

        // "Bot ngồi chờ" 0: what the list shows goes with the bots — within seconds, not after their time there; a round they
        // staged for a person meanwhile they play out first, held or not.
        world.Settings!.Rows = [.. world.Settings.Rows.Select(row => row with { ListPeak = 0 })];
        await world.RunFor(director, TimeSpan.FromSeconds(30));
        Assert.Empty(world.Tables());
        Assert.All(world.Store.Rounds, round => Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(round)));
        Assert.Empty(world.Log.Errors);
    }

    [Fact]
    public async Task A_person_who_taps_the_pool_sits_down_with_the_bots_waiting_there_and_they_play_the_person_at_once()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4);
        world.FundBots(40);
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);

        // Before the pool's first round staged for a person (part E: its own test below).
        await world.RunFor(director, TimeSpan.FromSeconds(25));

        // The pool's one table: all the bots its tile counts, there in the person's very first snapshot.
        var waiting = Assert.Single(world.Tables(), table => table.Places == 4).Glance.Seated;
        Assert.Equal(3, waiting.Length);
        var person = await world.JoinAsync(Person);
        var coins = world.Store.Total;
        var snapshot = Payloads(person.Watch).First(payload => payload["cmd"]?.GetValue<long>() == TableWire.Snapshot);
        var there = snapshot["ps"]!.AsArray().Select(row => PlayerOf(row!["uid"]!)).Where(player => player != Person).ToList();
        Assert.Equal(waiting.Order(), there.Order());

        var client = new TienLenBotPlayer(Person, TienLenLightBombs, new NoviceBrain(TienLenLightBombs), new CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(TienLenWire.Finish), "the round's result");
        if (!InstantWin(person.Watch))
        {
            Assert.Contains(TienLenWire.Deal, Commands(person.Watch));
            Assert.Contains(MovesIn(person.Watch, TienLenWire.Move), move => move.Player != Person && move.Played);
        }

        Assert.Equal(coins, world.Store.Total);
        Assert.Empty(world.Log.Errors);
    }

    [Fact]
    public async Task A_bot_sent_to_the_table_a_person_opened_books_that_very_table_whatever_the_bots_own_tables_of_the_pool_wait()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4);
        world.FundBots(40);
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);
        await world.RunFor(director, TimeSpan.FromMinutes(2));

        // A new table of the person's own: a join into the pool would be matched to the older tables of the bots that wait.
        var person = await world.JoinAsync(Person, createNew: true);
        var tableId = person.Binding.TableId;
        Assert.Contains(world.Tables(), table => table.Places == 4 && table.TableId != tableId);

        await world.RunAsync(director, person: null, () => world.Seated(tableId).Count(player => player != Person) == 3, "three bots at the person's table");
        Assert.Empty(world.Log.Errors);
    }

    [Fact]
    public async Task At_a_lieng_pool_the_bots_that_wait_buy_their_chips_keep_their_places_and_deal_no_round_but_one_staged_for_a_person()
    {
        await using var world = await World.StartAsync(new LiengGame(global::Games.Lieng.LiengVariants.OneBettingRoundGameId, TableWireKind.Sunwin), new LiengBotGame(global::Games.Lieng.LiengVariants.OneBettingRoundGameId), seats: 5);
        world.FundBots(40);
        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);

        // A seat short of chips is taken away after 30 s even where nobody waits: the bots that wait buy theirs.
        await world.RunFor(director, TimeSpan.FromMinutes(5));
        var seated = world.Tables().SelectMany(table => table.Glance.Seated).ToList();
        Assert.NotEmpty(seated);
        Assert.All(seated, bot => Assert.True(world.Store.StackOf(bot) > 0, $"Bot {bot} waits with no chips."));

        // No round but what each pool stages for a person: one in play a pool at the most (the tables of five and of nine are two).
        Assert.All(world.Tables().Where(table => table.Glance.InPlay).GroupBy(table => table.Places), pool => Assert.Single(pool));
        Assert.Equal(coins, world.Store.Total);
        Assert.Empty(world.Log.Errors);
    }

    /// <param name="skill">2 the baseline · 3 the expert, through the real frames and the bot's own reader.</param>
    /// <param name="gameId">The version: Sunwin's 2, or the generation-B clients' 2002 — pair straights — on their wire.</param>
    /// <param name="wire">The host's wire: the bots read the frames of either.</param>
    [Theory]
    [InlineData(2, global::Games.SamLoc.SamLocVariants.FoursOnlyGameId, TableWireKind.Sunwin)]
    [InlineData(3, global::Games.SamLoc.SamLocVariants.FoursOnlyGameId, TableWireKind.Sunwin)]
    [InlineData(2, global::Games.SamLoc.SamLocVariants.PairStraightsGameId, TableWireKind.GenerationB)]
    [InlineData(3, global::Games.SamLoc.SamLocVariants.PairStraightsGameId, TableWireKind.GenerationB)]
    public async Task At_a_sam_table_the_bots_answer_bao_sam_play_a_round_the_table_takes_and_leave_once_played(short skill, int gameId, TableWireKind wire)
    {
        await using var world = await World.StartAsync(new SamLocGame(gameId, wire), new SamLocBotGame(gameId), seats: 5, wire: wire);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, skill);
        await world.RunAsync(director, person: null, () => world.Seated(tableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots seated and ready");

        var rules = global::Games.SamLoc.SamLocVariants.Of(gameId).Rules;
        var client = new SamLocBotPlayer(Person, rules, new SamLocRules.NoviceBrain(rules), new SamLocRules.CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(SamLocWire.Finish), "the round's result");

        // A win at the deal ends the round before anybody is asked (one deal in a hundred or so): nothing to answer or play.
        var result = Payloads(person.Watch).Last(payload => payload["cmd"]?.GetValue<long>() == SamLocWire.Finish);
        if (result["fP"] is not null)
        {
            Assert.Contains(SamLocWire.Deal, Commands(person.Watch));
            var opened = Payloads(person.Watch).Single(payload => payload["cmd"]?.GetValue<long>() == SamLocWire.Turn && payload["fP"] is null);
            if (opened["tP"]?["ib"] is null)
            {
                // Nobody declared: every seat said "Không Sâm" before the play opened, each bot among them.
                Assert.Superset(Bots.ToHashSet(), DeclinedIn(person.Watch).ToHashSet());
            }

            Assert.Contains(MovesIn(person.Watch, SamLocWire.Turn), move => Bots.Contains(move.Player) && move.Played);
        }

        Assert.Empty(world.Log.Errors);
        BotsPlayedTheirOwnTurns(world);
        Assert.Equal(coins, world.Store.Total);

        await world.RunAsync(director, person: null, () => !world.Seated(tableId).Any(Bots.Contains), "the bots gone");
        Assert.All(world.Store.Rounds, round => Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(round)));
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// The bots talk at a person's table (docs/THIET-KE-BOT-GAME-BAI.md §13), through the rooms as a page would: nothing before the person's
    /// first deal — at an anonymous table the client shows no chat until then —, then lines under the bots' own names, round after round; the
    /// person's page, drawn anew, is shown what was said. The rounds are played as ever.
    /// </summary>
    [Fact]
    public async Task The_bots_talk_at_a_persons_table_once_the_person_is_dealt_in_and_a_page_drawn_anew_shows_what_was_said()
    {
        const int gameId = global::Games.SamLoc.SamLocVariants.PairStraightsGameId;
        await using var world = await World.StartAsync(new SamLocGame(gameId, TableWireKind.GenerationB), new SamLocBotGame(gameId), seats: 5, wire: TableWireKind.GenerationB);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        world.FundBots(3);
        var coins = world.Store.Total;
        var talk = new CardBotTalk(knobs: null, withoutKnobs: 600, (_, _) => null, instant => instant.ToOffset(TimeSpan.FromHours(7)).Hour, new Random(5));
        var director = world.Director(botsPerTable: 3, rounds: 20, talk: talk);
        await world.RunAsync(director, person: null, () => world.Seated(tableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots seated and ready");
        Assert.Empty(ChatOf(person.Watch));

        var rules = global::Games.SamLoc.SamLocVariants.Of(gameId).Rules;
        var client = new SamLocBotPlayer(Person, rules, new SamLocRules.NoviceBrain(rules), new SamLocRules.CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => ChatOf(person.Watch).Count >= 8, "eight lines of the bots");

        var said = ChatOf(person.Watch);
        Assert.All(said, line => Assert.Contains(line.Writer, Bots));
        Assert.True(said.Select(line => line.Writer).Distinct().Count() > 1, "One bot spoke alone.");
        Assert.Equal(said.Count, said.Select(line => line.Text).Distinct().Count());
        var commands = Commands(person.Watch).ToList();
        Assert.True(commands.IndexOf(SamLocWire.Deal) is >= 0 and var deal && deal < commands.IndexOf(TableWire.Chat), "A bot spoke before the person was dealt in.");

        // The person's page comes back on another socket: its 202 carries the lines, each under its bot's name.
        var back = await world.RejoinAsync(Person, tableId);
        await world.AtRestAsync("the page back");
        var history = Payloads(back.Watch).First(payload => payload["cmd"]?.GetValue<long>() == TableWire.Snapshot)["cH"]!.AsArray();
        Assert.Equal(said.Select(line => (line.Writer, line.Text)), history.Select(line => (PlayerOf(line!["uid"]!), line["mgs"]!.GetValue<string>())).Take(said.Count));
        Assert.All(history, line => Assert.StartsWith("Bot ", line!["fu"]!.GetValue<string>(), StringComparison.Ordinal));

        BotsPlayedTheirOwnTurns(world);
        Assert.Equal(coins, world.Store.Total);
        Assert.Empty(world.Log.Errors);
    }

    /// <param name="gameId">The version: Sunwin's 4, or the generation-B clients' 2004 — scaled scoops — on their wire.</param>
    /// <param name="wire">The host's wire: the bots read the frames of either.</param>
    [Theory]
    [InlineData(global::Games.MauBinh.MauBinhVariants.FlatScoopsGameId, TableWireKind.Sunwin)]
    [InlineData(global::Games.MauBinh.MauBinhVariants.ScaledScoopsGameId, TableWireKind.GenerationB)]
    public async Task At_a_mau_binh_table_the_bots_say_ready_lay_out_their_rows_and_leave_once_the_round_is_settled(int gameId, TableWireKind wire)
    {
        await using var world = await World.StartAsync(new MauBinhGame(gameId, wire), new MauBinhBotGame(gameId), seats: 4, wire: wire);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3);

        // The person — the owner, whose page says "ready" by itself when invited — and the bots, each ready as it sits: the
        // table counts down and deals the ready seats; everybody lays out rows; the round settles.
        var rules = global::Games.MauBinh.MauBinhVariants.Of(gameId).Rules;
        var client = new MauBinhBotPlayer(Person, rules, new MauBinhRules.BaselineArranger(rules), new MauBinhRules.CryptoRandomSource());
        DateTimeOffset? dealtAt = null;
        DateTimeOffset? settledAt = null;
        await world.RunAsync(director, (person, client), () =>
        {
            var commands = Commands(person.Watch).ToList();
            dealtAt ??= commands.Contains(MauBinhWire.Deal) ? world.Time.GetUtcNow() : null;
            settledAt ??= commands.Contains(MauBinhWire.Finish) ? world.Time.GetUtcNow() : null;
            return settledAt is not null;
        }, "the round's result");

        Assert.Empty(world.Log.Errors);

        // Every bot dealt in said "Xếp Xong" itself: the round closed before its clock, when the last seat said it — whose
        // 603 the table does not tell (the 602 follows at once); every other seat's it does.
        Assert.True(settledAt - dealtAt < MauBinhClock.ArrangeBar, $"The round closed by its clock {settledAt - dealtAt} after the deal: a seat was laid out by the machine.");
        var deal = Payloads(person.Watch).First(payload => payload["cmd"]?.GetValue<long>() == MauBinhWire.Deal);
        var dealtBots = deal["lpi"]!.AsArray().Select(uid => PlayerOf(uid!)).Where(Bots.Contains).ToHashSet();
        Assert.NotEmpty(dealtBots);
        var done = Payloads(person.Watch)
            .Where(payload => payload["cmd"]?.GetValue<long>() == MauBinhWire.Arranged && payload["iar"]?.GetValue<bool>() == true)
            .Select(payload => PlayerOf(payload["uid"]!))
            .ToHashSet();
        Assert.True(dealtBots.Except(done).Count() <= 1, $"Bots dealt in: {string.Join(", ", dealtBots)}; done: {string.Join(", ", done)}.");
        Assert.Equal(coins, world.Store.Total);

        await world.RunAsync(director, person: null, () => !world.Seated(tableId).Any(Bots.Contains), "the bots gone");
        Assert.All(world.Store.Rounds, round => Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(round)));
        Assert.Empty(world.Log.Errors);
    }

    /// <param name="skill">2 the baseline · 3 the expert, reading every seat's bets from the real frames (the fallback of the brain that sees).</param>
    /// <param name="wire">The host's wire: the bots read the frames of either (docs/cong/go88/HOP-DONG-POKER.md).</param>
    [Theory]
    [InlineData(2, TableWireKind.Sunwin)]
    [InlineData(3, TableWireKind.Sunwin)]
    [InlineData(3, TableWireKind.GenerationB)]
    public async Task At_a_poker_table_the_bots_book_the_table_buy_their_chips_bet_and_leave_with_them_once_the_round_is_settled(short skill, TableWireKind wire)
    {
        await using var world = await World.StartAsync(new PokerGame(wire), new PokerBotGame(), seats: 5, wire: wire);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, skill);

        // The person buys chips and says "ready" as its page does; each bot books the table, joins it, buys its chips and says
        // "ready"; the table counts down and deals the ready seats; everybody bets, street by street; the round settles.
        var client = new PokerBotPlayer(Person, new PokerRules.NoviceBrain(), new PokerRules.CryptoShuffleSource(), buyIn: 6_000);
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(PokerWire.Finish), "the round's result");

        Assert.Empty(world.Log.Errors);
        var boughtIn = Payloads(person.Watch).Where(payload => payload["cmd"]?.GetValue<long>() == TableWire.BuyIn).Select(payload => PlayerOf(payload["uid"]!)).ToHashSet();
        var deal = Payloads(person.Watch).First(payload => payload["cmd"]?.GetValue<long>() == PokerWire.Deal);
        var dealtBots = deal["lpi"]!.AsArray().Select(uid => PlayerOf(uid!)).Where(Bots.Contains).ToHashSet();
        Assert.NotEmpty(dealtBots);
        Assert.Superset(dealtBots, boughtIn);
        Assert.Equal(coins, world.Store.Total);

        // Their round played, the bots leave — and their chips go back to their wallets when their sittings' rows end.
        await world.RunAsync(
            director,
            person: null,
            () => !world.Seated(tableId).Any(Bots.Contains) && dealtBots.All(bot => world.Store.StackOf(bot) == 0),
            "the bots gone, their chips back");
        Assert.Equal(coins, world.Store.Total);
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// A bot at the longest it may think, over a whole round of the slowest kind of its table: the deal's animation, the look, the think,
    /// and on each street the cards turned first — all within the turn's clock, so no machine plays a turn for a bot.
    /// </summary>
    [Fact]
    public async Task A_poker_bot_at_the_longest_it_may_think_still_moves_before_the_tables_clock()
    {
        await using var world = await World.StartAsync(new PokerGame(TableWireKind.Sunwin), new PokerBotGame(), seats: 5);
        var person = await world.JoinAsync(Person);
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var director = world.Director(botsPerTable: 3, 3, rounds: 30, think: (int)new PokerBotGame().MostThink.TotalMilliseconds);
        var client = new PokerBotPlayer(Person, new PokerRules.NoviceBrain(), new PokerRules.CryptoShuffleSource(), buyIn: 6_000);
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(PokerWire.Finish), "the round's result");

        var settled = world.Store.Calls.First(call => call.What == "settle").RoundId;
        Assert.Contains(MovesIn(person.Watch, PokerWire.Turn), move => Bots.Contains(move.Player));
        var seats = ((HoldRequest)world.Store.Calls.First(call => call.What == "hold" && call.RoundId == settled).Request!).Seats;
        var botSeats = seats.Where(seat => Bots.Contains(seat.PlayerId)).Select(seat => seat.Seat).ToHashSet();
        Assert.NotEmpty(botSeats);
        Assert.All(SettledSeats(world, settled).Where(seat => botSeats.Contains(seat.Seat)), seat => Assert.Equal(0, seat.MachineTurns));
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// Poker's pools stage a round as Liêng's do: the countdown of bots alone, the streets played, and on the river the turn that may be
    /// the round's last held for a person; one such round a pool (the tables of five and of nine are two), held minutes on; nothing is
    /// made or lost.
    /// </summary>
    [Fact]
    public async Task At_a_poker_pool_the_bots_buy_their_chips_and_hold_a_staged_round_on_the_river()
    {
        await using var world = await World.StartAsync(new PokerGame(TableWireKind.Sunwin), new PokerBotGame(), seats: 5);
        world.FundBots(40);
        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);
        await world.RunAsync(director, person: null, () => world.Tables().Any(table => table.Glance.Held), "a Poker round held for a person");

        var held = world.Tables().Where(table => table.Glance.Held).Select(table => (table.TableId, Round: RoundAt(world, table.TableId))).ToList();
        await world.RunFor(director, TimeSpan.FromMinutes(5));
        Assert.All(held, table => Assert.True(world.Directory.Find(table.TableId)!.Glance.Held, $"Table {table.TableId} no longer holds its round."));
        Assert.All(held, table => Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(table.Round)));
        Assert.All(world.Tables().Where(table => table.Glance.InPlay).GroupBy(table => table.Places), pool => Assert.Single(pool));
        Assert.Equal(coins, world.Store.Total);
        Assert.Empty(world.Log.Errors);
    }

    /// <param name="skill">2 the baseline · 3 the expert, reading every seat's raises from the real frames.</param>
    /// <param name="gameId">The version: Sunwin's 5, or the generation-B clients' 2005 — three betting rounds — on their wire.</param>
    /// <param name="wire">The host's wire: the bots read the frames of either.</param>
    [Theory]
    [InlineData(2, global::Games.Lieng.LiengVariants.OneBettingRoundGameId, TableWireKind.Sunwin)]
    [InlineData(3, global::Games.Lieng.LiengVariants.OneBettingRoundGameId, TableWireKind.Sunwin)]
    [InlineData(2, global::Games.Lieng.LiengVariants.ThreeBettingRoundsGameId, TableWireKind.GenerationB)]
    [InlineData(3, global::Games.Lieng.LiengVariants.ThreeBettingRoundsGameId, TableWireKind.GenerationB)]
    public async Task At_a_lieng_table_the_bots_book_the_table_buy_their_chips_bet_and_leave_with_them_once_the_round_is_settled(short skill, int gameId, TableWireKind wire)
    {
        await using var world = await World.StartAsync(new LiengGame(gameId, wire), new LiengBotGame(gameId), seats: 5, wire: wire);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, skill);

        // The person buys chips and says "ready" as its page does; each bot books the table, joins it, buys its chips and
        // says "ready"; the table counts down and deals the ready seats; everybody bets; the round settles.
        var client = new LiengBotPlayer(Person, global::Games.Lieng.LiengVariants.Of(gameId).Rules, new LiengRules.NoviceBrain(), new LiengRules.CryptoShuffleSource(), buyIn: 3_000);
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(LiengWire.Finish), "the round's result");

        Assert.Empty(world.Log.Errors);
        var boughtIn = Payloads(person.Watch).Where(payload => payload["cmd"]?.GetValue<long>() == TableWire.BuyIn).Select(payload => PlayerOf(payload["uid"]!)).ToHashSet();
        var deal = Payloads(person.Watch).First(payload => payload["cmd"]?.GetValue<long>() == LiengWire.Deal);
        var dealtBots = deal["lpi"]!.AsArray().Select(uid => PlayerOf(uid!)).Where(Bots.Contains).ToHashSet();
        Assert.NotEmpty(dealtBots);
        Assert.Superset(dealtBots, boughtIn);
        Assert.Contains(MovesIn(person.Watch, LiengWire.Turn), move => Bots.Contains(move.Player));
        BotsPlayedTheirOwnTurns(world);
        Assert.Equal(coins, world.Store.Total);

        // Their round played, the bots leave — and their chips go back to their wallets when their sittings' rows end.
        await world.RunAsync(
            director,
            person: null,
            () => !world.Seated(tableId).Any(Bots.Contains) && dealtBots.All(bot => world.Store.StackOf(bot) == 0),
            "the bots gone, their chips cashed out");
        Assert.All(world.Store.Rounds, round => Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(round)));
        Assert.Equal(coins, world.Store.Total);
        Assert.Empty(world.Log.Errors);
    }

    /// <param name="skill">2 the baseline · 3 the expert, weighing its eats and throws over the whole table it read from the real frames.</param>
    /// <param name="gameId">The version: Sunwin's 8, or the generation-B clients' 2008 — rising eats — on their wire.</param>
    /// <param name="wire">The host's wire: the bots read the frames of either.</param>
    [Theory]
    [InlineData(2, global::Games.Phom.PhomVariants.FlatEatsGameId, TableWireKind.Sunwin)]
    [InlineData(3, global::Games.Phom.PhomVariants.FlatEatsGameId, TableWireKind.Sunwin)]
    [InlineData(2, global::Games.Phom.PhomVariants.RisingEatsGameId, TableWireKind.GenerationB)]
    [InlineData(3, global::Games.Phom.PhomVariants.RisingEatsGameId, TableWireKind.GenerationB)]
    public async Task At_a_phom_table_the_bots_draw_eat_lay_and_throw_a_round_the_table_takes_and_leave_once_played(short skill, int gameId, TableWireKind wire)
    {
        await using var world = await World.StartAsync(new PhomGame(gameId, wire), new PhomBotGame(gameId), seats: 4, wire: wire);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        foreach (var bot in Bots)
        {
            world.Store.Fund(bot, 10_000_000);
        }

        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, skill);
        await world.RunAsync(director, person: null, () => world.Seated(tableId).Count(Bots.Contains) == 3 && ReadyFrom(person.Watch).Where(Bots.Contains).Distinct().Count() == 3, "three bots seated and ready");

        // The person — the owner — starts, and the round is played to its end: every bot draws or eats and throws its cards.
        var client = new PhomBotPlayer(Person, global::Games.Phom.PhomVariants.Of(gameId).Rules, new PhomRules.NoviceBrain(), new PhomRules.CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => Commands(person.Watch).Contains(PhomWire.Finish), "the round's result");

        Assert.Empty(world.Log.Errors);
        Assert.Contains(PhomWire.Deal, Commands(person.Watch));
        var thrownBy = Payloads(person.Watch)
            .Where(payload => payload["cmd"]?.GetValue<long>() == PhomWire.Turn && payload["fP"] is JsonObject)
            .Select(payload => PlayerOf(payload["fP"]!["uid"]!))
            .ToHashSet();
        Assert.Superset(Bots.ToHashSet(), thrownBy);
        BotsPlayedTheirOwnTurns(world);
        Assert.Equal(coins, world.Store.Total);

        await world.RunAsync(director, person: null, () => !world.Seated(tableId).Any(Bots.Contains), "the bots gone");
        Assert.All(world.Store.Rounds, round => Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(round)));
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// The first round settled: every bot dealt into it played its own turns — none by the table's clock, which plays a seat's turn for
    /// it when its bar runs out, and whose moves count as the bot's in the frames.
    /// </summary>
    private static void BotsPlayedTheirOwnTurns(World world)
    {
        var settled = world.Store.Calls.First(call => call.What == "settle").RoundId;
        var held = ((HoldRequest)world.Store.Calls.First(call => call.What == "hold" && call.RoundId == settled).Request!).Seats;
        var botSeats = held.Where(seat => Bots.Contains(seat.PlayerId)).Select(seat => seat.Seat).ToHashSet();
        Assert.NotEmpty(botSeats);
        Assert.All(SettledSeats(world, settled).Where(seat => botSeats.Contains(seat.Seat)), seat => Assert.Equal(0, seat.MachineTurns));
    }

    /// <summary>
    /// Part E (docs/THIET-KE-BOT-GAME-BAI.md §4.8; the owner 2026-10-29: "khoảng 30% lần vào thấy bot đang chơi dở gần hết"): a
    /// pool of tables of four now and then has a round staged for a person — dealt to the bots of its table, played to near its
    /// end and held there, for minutes, no clock running out on it —; the person who comes then watches the bots play it out
    /// within half a minute, and is dealt the next round with them, which they stay for; no coin is made or lost.
    /// </summary>
    [Fact]
    public async Task A_pool_of_tables_of_four_holds_a_round_its_bots_staged_and_the_person_sent_there_watches_it_played_out_then_plays()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4, new HeldDraw(0));
        world.FundBots(40);
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);
        await world.RunAsync(director, person: null, () => world.Tables().Any(table => table.Glance.Held), "a round held for a person");

        // One table of the pool is held; its round is the one in play there. (A staged round may end before it is near its end —
        // a win at the deal, the last cards in one play —: the pool stages another, and that is the one held.)
        var held = Assert.Single(world.Tables(), table => table.Glance.Held);
        Assert.Equal(4, held.Places);
        var staged = RoundAt(world, held.TableId);
        var dealt = world.Store.Rounds.Count;

        // Minutes on: still held — no clock ran out on it, and no other round of bots alone was dealt.
        await world.RunFor(director, CardBotSeat.HoldMost - TimeSpan.FromMinutes(1));
        Assert.True(world.Directory.Find(held.TableId)!.Glance.Held);
        Assert.Equal(dealt, world.Store.Rounds.Count);

        // A person taps the pool and is sent to the held table: its bots play the round out within half a minute.
        var person = await world.JoinAsync(Person);
        var coins = world.Store.Total;
        Assert.Equal(held.TableId, person.Binding.TableId);
        var joined = world.Time.GetUtcNow();
        var client = new TienLenBotPlayer(Person, TienLenLightBombs, new NoviceBrain(TienLenLightBombs), new CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => world.Store.StatusOf(staged) == CardRoundStatus.Settled, "the staged round settled");
        Assert.True(world.Time.GetUtcNow() - joined < TimeSpan.FromSeconds(30), $"The bots took {world.Time.GetUtcNow() - joined} to play the held round out.");
        Assert.All(SettledSeats(world, staged), seat => Assert.Equal(0, seat.MachineTurns));

        // The next round at the table deals the person in with the bots, and they are still there for it.
        await world.RunAsync(
            director,
            (person, client),
            () => RoundAt(world, held.TableId) is var next && next != staged && world.Store.StatusOf(next) == CardRoundStatus.Settled,
            "the person's round settled");
        var dealtIn = DealtIn(world, RoundAt(world, held.TableId));
        Assert.Contains(Person, dealtIn);
        Assert.Contains(dealtIn, player => player != Person);
        Assert.Equal(coins, world.Store.Total);
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// Nobody comes: the bots of a staged round hold it <see cref="CardBotSeat.HoldMost"/>, then play it out themselves — no
    /// machine plays a turn of it — and after the pool's pause the same table plays another: a pool has the one table, and it does
    /// not sit still for whoever comes back to look (§4.9).
    /// </summary>
    [Fact]
    public async Task A_staged_round_nobody_comes_to_is_played_out_by_its_bots_after_their_hold_and_after_a_pause_the_table_plays_another()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4);
        world.FundBots(40);
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);
        await world.RunAsync(director, person: null, () => world.Tables().Any(table => table.Glance.Held), "a round held for a person");
        var first = Assert.Single(world.Tables(), table => table.Glance.Held).TableId;
        var staged = RoundAt(world, first);

        await world.RunFor(director, CardBotSeat.HoldMost + TimeSpan.FromMinutes(1));
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(staged));
        Assert.All(SettledSeats(world, staged), seat => Assert.Equal(0, seat.MachineTurns));

        await world.RunAsync(director, person: null, () => RoundAt(world, first) != staged && world.Directory.Find(first)!.Glance.Held, "another round held at the table");
        Assert.Equal(first, Assert.Single(world.Tables(), table => table.Places == 4).TableId);
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// The host retires while a round is held for a person (each deploy's switch of colours): the table lifts its hold, and the bot
    /// that held its move plays it, before the turn's clock runs out — no machine plays a turn of the round.
    /// </summary>
    [Fact]
    public async Task A_host_that_retires_has_a_held_round_played_out_by_its_bots_no_machines_turn()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4);
        world.FundBots(40);
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);
        await world.RunAsync(director, person: null, () => world.Tables().Any(table => table.Glance.Held), "a round held for a person");
        var staged = RoundAt(world, Assert.Single(world.Tables(), table => table.Glance.Held).TableId);

        world.Directory.Retire();
        await world.RunFor(director, TimeSpan.FromMinutes(1));
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(staged));
        Assert.All(SettledSeats(world, staged), seat => Assert.Equal(0, seat.MachineTurns));
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// A person plays a round with the bots and leaves: the bots go on playing among themselves within seconds, as players would —
    /// half an hour before the pool's next staged round is due —, and whoever comes back to look finds them at it (§4.9; the owner
    /// 2026-10-31: "dù có thoát ra nhiều lần vào lại cũng không phát hiện").
    /// </summary>
    [Fact]
    public Task The_bots_a_person_leaves_go_on_playing_among_themselves_and_who_comes_back_finds_them_at_it() => BotsAPersonLeavesAsync(levers: null);

    /// <summary>
    /// The same when the pool's first staged round is won at the deal: that round is over at its one 252, never held — a machine
    /// asks for the hold near the end of a round in play (TableActor.Staging.cs, OnHold) — and the pool's next is the half hour
    /// off. Red before: "Never: a round held for a person", one first deal in a hundred or so.
    /// </summary>
    [Fact]
    public async Task The_bots_a_person_leaves_go_on_playing_among_themselves_after_a_first_staged_round_won_at_the_deal()
    {
        var levers = new WinAtTheDeal();
        await BotsAPersonLeavesAsync(levers);
        Assert.Equal(1, levers.Used);
    }

    private static async Task BotsAPersonLeavesAsync(WinAtTheDeal? levers)
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4, dealer: levers is null ? null : new TableDealer(levers, NullLogger.Instance));
        world.FundBots(40);
        var director = world.Director(botsPerTable: 3, rounds: 9, listPeak: 40, reserve: 40, onlyStake: 100, stagePause: TimeSpan.FromMinutes(30));

        // The pool's first staged round, so that its next is half an hour off; the person arrives there, and plays the next with them.
        // A round held for a person is only the way there: whatever way the staged round ended, the pool's next is a stage pause
        // after it (CardBotDirector.cs:282, StageRoundsAsync), and a round won at the deal is over without a hold.
        await world.RunAsync(
            director,
            person: null,
            () => world.Tables().Any(table => table.Glance.Held) || world.Store.Rounds.Any(round => world.Store.StatusOf(round) == CardRoundStatus.Settled),
            "the pool's first staged round held for a person, or over");
        if (levers is not null)
        {
            Assert.Equal(1, levers.Used);
            Assert.DoesNotContain(world.Tables(), table => table.Glance.Held);
        }

        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        var client = new TienLenBotPlayer(Person, TienLenLightBombs, new NoviceBrain(TienLenLightBombs), new CryptoShuffleSource());
        await world.RunAsync(director, (person, client), () => DealtIn(world, RoundAt(world, tableId)).Contains(Person) && !world.Directory.Find(tableId)!.Glance.InPlay, "the person's round");
        var played = RoundAt(world, tableId);
        Assert.Equal(RoomLeave.Left, await world.LeaveAsync(Person, person.Binding));

        var left = world.Time.GetUtcNow();
        await world.RunAsync(director, person: null, () => RoundAt(world, tableId) != played && world.Directory.Find(tableId)!.Glance.InPlay, "the bots at a round of their own");
        Assert.True(world.Time.GetUtcNow() - left < TimeSpan.FromSeconds(30), $"The bots went on after {world.Time.GetUtcNow() - left}.");
        Assert.DoesNotContain(Person, DealtIn(world, RoundAt(world, tableId)));

        // The person taps the tile again: at the same table, among them, in play.
        var back = await world.JoinAsync(Person);
        Assert.Equal(tableId, back.Binding.TableId);
        Assert.True(world.Directory.Find(tableId)!.Glance.InPlay);
        var client2 = new TienLenBotPlayer(Person, TienLenLightBombs, new NoviceBrain(TienLenLightBombs), new CryptoShuffleSource());
        var theirs = RoundAt(world, tableId);
        await world.RunAsync(director, (back, client2), () => world.Store.StatusOf(theirs) == CardRoundStatus.Settled, "their round settled");
        Assert.All(SettledSeats(world, theirs), seat => Assert.Equal(0, seat.MachineTurns));
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// A person opens a table of their own in a pool that has its bots' table, bots come to sit with them, and they leave: two tables
    /// no person sits at give way to the fullest, and what the tile sums is again who a person sits down with (§4.9).
    /// </summary>
    [Fact]
    public async Task A_second_table_of_a_pool_gives_way_once_no_person_sits_there()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4);
        world.FundBots(40);
        var director = world.Director(botsPerTable: 2, rounds: 9, listPeak: 40, reserve: 40, onlyStake: 100);
        await world.RunFor(director, TimeSpan.FromSeconds(25));
        var waiting = Assert.Single(world.Tables(), table => table.Places == 4).TableId;

        var person = await world.JoinAsync(Person, createNew: true);
        Assert.NotEqual(waiting, person.Binding.TableId);
        await world.RunAsync(director, person: null, () => world.Seated(person.Binding.TableId).Count(player => player != Person) == 2, "two bots beside the person");

        // While a person sits there the pool opens nothing more.
        Assert.Equal(2, world.Tables().Count(table => table.Places == 4));
        Assert.Equal(RoomLeave.Left, await world.LeaveAsync(Person, person.Binding));

        await world.RunAsync(director, person: null, () => world.Tables().Count(table => table.Places == 4 && !table.Glance.Closed) == 1, "one table left in the pool");
        var left = Assert.Single(world.Tables(), table => table.Places == 4 && !table.Glance.Closed);
        Assert.InRange(left.Glance.Seated.Length, 1, 3);
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// The game's switch closes while a round is held for a person (the lead's review of part E, L2): its pools are held no
    /// more, their bots are asked to leave a few a look — the one that holds the round lets it go —, the round is played out
    /// with no machine's turn, and no other round is dealt or held.
    /// </summary>
    [Fact]
    public async Task A_game_closed_while_a_round_is_held_has_it_played_out_and_deals_no_other()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4);
        world.FundBots(40);
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);
        await world.RunAsync(director, person: null, () => world.Tables().Any(table => table.Glance.Held), "a round held for a person");
        var held = Assert.Single(world.Tables(), table => table.Glance.Held);
        var staged = RoundAt(world, held.TableId);

        world.GameOpen = false;
        await world.RunFor(director, TimeSpan.FromMinutes(1));
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(staged));
        Assert.All(SettledSeats(world, staged), seat => Assert.Equal(0, seat.MachineTurns));
        Assert.DoesNotContain(world.Tables(), table => table.Glance.Held || table.Glance.InPlay);
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// A person sits down at a table whose bots were just let stage a round, and leaves before it is dealt: the table took the
    /// permit back with the person's arrival, and so did its bots — none starts a round the table would refuse (production
    /// 2026-10-30: a tap that came and went in the bots' window); they go on only on a permit of the director's after the person left.
    /// </summary>
    [Fact]
    public async Task A_person_who_sits_down_at_a_table_its_bots_were_let_stage_and_leaves_again_has_no_start_of_theirs_refused()
    {
        await using var world = await World.StartAsync(new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, TableWireKind.Sunwin), new TienLenBotGame(global::Games.TienLen.TienLenVariants.LightBombsGameId), seats: 4);
        world.FundBots(40);
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);
        long? staged = null;
        await world.RunAsync(
            director,
            person: null,
            () => (staged = world.Log.Lines.Select(line => StagedAt().Match(line.Line)).Where(match => match.Success).Select(match => (long?)long.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault()) is not null,
            "a table let stage a round");

        // In the bots' window, before their start: a person sits down there — long enough for the bots to say "ready" with a
        // person there —, and leaves. No start of theirs is refused after.
        var person = await world.JoinTableAsync(Person, staged!.Value);
        await world.RunFor(director, TimeSpan.FromSeconds(3));
        Assert.Equal(RoomLeave.Left, await world.LeaveAsync(Person, person.Binding));
        await world.RunFor(director, TimeSpan.FromMinutes(1));
        Assert.Empty(world.Log.Errors);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"table (\d+) deals its \d+ bots a round staged for a person")]
    private static partial System.Text.RegularExpressions.Regex StagedAt();

    /// <summary>
    /// Part E at tables that count down, of the table stack: the bots of a Liêng table, their chips bought, are let start a
    /// round — the countdown of bots alone — and hold it before what may be the betting's last turn; one such round a pool
    /// (the tables of five and of nine are two), held minutes on; nothing is made or lost.
    /// </summary>
    [Fact]
    public async Task At_a_lieng_pool_the_staged_round_counts_down_for_bots_alone_and_is_held_before_the_bettings_last_turn()
    {
        await using var world = await World.StartAsync(new LiengGame(global::Games.Lieng.LiengVariants.OneBettingRoundGameId, TableWireKind.Sunwin), new LiengBotGame(global::Games.Lieng.LiengVariants.OneBettingRoundGameId), seats: 5);
        world.FundBots(40);
        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);
        await world.RunAsync(director, person: null, () => world.Tables().Any(table => table.Glance.Held), "a Liêng round held for a person");

        var held = world.Tables().Where(table => table.Glance.Held).Select(table => (table.TableId, Round: RoundAt(world, table.TableId))).ToList();
        await world.RunFor(director, TimeSpan.FromMinutes(5));
        Assert.All(held, table => Assert.True(world.Directory.Find(table.TableId)!.Glance.Held, $"Table {table.TableId} no longer holds its round."));
        Assert.All(held, table => Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(table.Round)));
        Assert.All(world.Tables().Where(table => table.Glance.InPlay).GroupBy(table => table.Places), pool => Assert.Single(pool));
        Assert.Equal(coins, world.Store.Total);
        Assert.Empty(world.Log.Errors);
    }

    // The round a table last sent a hold for: the one in play there, or its last.
    private static long RoundAt(World world, long tableId) =>
        world.Store.Calls.Where(call => call.What == "hold" && ((HoldRequest)call.Request!).TableId == tableId).Select(call => call.RoundId).Last();

    // Who a round dealt in, as its hold named them: a win at the deal shows the person no 250.
    private static long[] DealtIn(World world, long roundId) =>
        [.. ((HoldRequest)world.Store.Calls.First(call => call.What == "hold" && call.RoundId == roundId).Request!).Seats.Select(seat => seat.PlayerId)];

    // The round the watch saw end was a win at the deal: its 252 has no fP (TienLenFrames.InstantWin).
    private static bool InstantWin(RecordingWatch watch) =>
        Payloads(watch).Last(payload => payload["cmd"]?.GetValue<long>() == TienLenWire.Finish)["fP"] is null;

    private static System.Collections.Immutable.ImmutableArray<Platform.Infrastructure.Tables.SeatSettlement> SettledSeats(World world, long roundId) =>
        ((SettleRequest)world.Store.Calls.Single(call => call.What == "settle" && call.RoundId == roundId).Request!).Seats;

    private static IEnumerable<JsonObject> Payloads(RecordingWatch watch) => watch.Frames.OfType<JsonArray>().Select(frame => frame[1] as JsonObject).OfType<JsonObject>();

    private static IEnumerable<long> Commands(RecordingWatch watch) =>
        Payloads(watch).Select(payload => (long?)payload["cmd"]?.GetValue<long>()).OfType<long>();

    private static IEnumerable<long> ReadyFrom(RecordingWatch watch, int from = 0) =>
        watch.Frames.Skip(from).OfType<JsonArray>().Select(frame => frame[1] as JsonObject).OfType<JsonObject>()
            .Where(payload => payload["cmd"]?.GetValue<long>() == TableWire.Ready).Select(payload => PlayerOf(payload["uid"]!));

    private static List<(long Writer, string Text)> ChatOf(RecordingWatch watch) =>
        [.. Payloads(watch).Where(payload => payload["cmd"]?.GetValue<long>() == TableWire.Chat).Select(payload => (PlayerOf(payload["uid"]!), payload["mgs"]!.GetValue<string>()))];

    private static IEnumerable<long> DeclinedIn(RecordingWatch watch) =>
        Payloads(watch).Where(payload => payload["cmd"]?.GetValue<long>() == SamLocWire.Declined).Select(payload => PlayerOf(payload["uid"]!));

    private static IEnumerable<(long Player, bool Played)> MovesIn(RecordingWatch watch, long command) =>
        Payloads(watch)
            .Where(payload => payload["cmd"]?.GetValue<long>() == command && payload["fP"] is JsonObject)
            .Select(payload => (PlayerOf(payload["fP"]!["uid"]!), payload["fP"]!["pS"]!.GetValue<long>() == 1));

    private static long PlayerOf(JsonNode uid) => long.Parse(uid.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>One host's tables of one game over the fake store, the rooms, and a clock the test moves; and a director of bots over them.</summary>
    private sealed class World : IAsyncDisposable
    {
        private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(250);
        private readonly CancellationTokenSource _stop = new();
        private readonly Meters _meters = new();
        private readonly List<CardBotDirector> _directors = [];
        private readonly ITableGame _game;
        private readonly ICardBotGame _botGame;
        private readonly int _seats;
        private readonly Dictionary<long, Session> _sessions = [];
        private long _lastLogin = 100;

        private World(ITableGame game, ICardBotGame botGame, int seats, IRandomSource random, TableDealer? dealer, TableWireKind wire)
        {
            Time = new StagedClock(new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero));
            _game = game;
            _botGame = botGame;
            _seats = seats;
            Store = new FakeTableStore(Time);
            if (game.Rules.BuyIn is not null)
            {
                // A game of the table stack (card_game.money_model 2): a sitting ends with its cash-out.
                Store.StackGames.Add(game.GameId);
            }

            Clock = new TableClock(Time);
            Ids = new RoundIdPool(Store, RetryJitter.None, Time, Log);
            var writes = new RecordingWrites(Store, row => Directory!.HeldAs(row));
            var metrics = new TableMetrics(_meters);
            var services = new TableServices(Store, Ids, Clock, random, writes, RetryJitter.None, Time, TablePolicy.Default, metrics, Log)
            {
                Wire = wire,
                ChatLine = TaiXiuChatCommand.Line,
                GameIsOpen = _ => GameOpen,
                Dealer = dealer ?? TableDealer.Plain,
            };
            Directory = new TableDirectory(TableWorld.Host, [game], services);
            Rooms = new TableRooms(Directory, Store, writes, _ => false, Time, TablePolicy.Default, metrics, Log);

            // The tables' clock has no loop of its own here: the test tells the tables their deadlines, on its own thread (AtRest).
            // A loop asleep on the test's clock raced the test's telling, and told a table its deadline just after the test had seen
            // every table idle.
            _ = Ids.RunAsync(_stop.Token);
        }

        public StagedClock Time { get; }

        /// <summary>What every pool is to hold now; null for its one table's most.</summary>
        public int? PoolHolds { get; set; }

        public FakeTableStore Store { get; }

        public TableClock Clock { get; }

        public RoundIdPool Ids { get; }

        public TableDirectory Directory { get; }

        public TableRooms Rooms { get; }

        public RecordingLogger Log { get; } = new();

        /// <param name="random">The tables' source: the deals', and the rooms' draw between a held table and one that waits.</param>
        /// <param name="dealer">The tables' dealer, when a test has levers on the deal.</param>
        /// <param name="wire">The host's wire: Sunwin's unless a test names the generation-B wire (and gives a game drawn for it).</param>
        public static async Task<World> StartAsync(ITableGame game, ICardBotGame botGame, int seats, IRandomSource? random = null, TableDealer? dealer = null, TableWireKind wire = TableWireKind.Sunwin)
        {
            var world = new World(game, botGame, seats, random ?? new CryptoRandomSource(), dealer, wire);
            await StagedClock.InRealTimeAsync(() => world.Ids.Left >= RoundIdPool.Block, () => "The pool of round ids was never filled.");
            return world;
        }

        public System.Collections.Immutable.ImmutableArray<long> Seated(long tableId) => Directory.Find(tableId)?.Glance.Seated ?? [];

        /// <param name="createNew">The "create a table" popup: a new table, whatever tables wait in the pool.</param>
        public async Task<(RoomBinding Binding, RecordingWatch Watch)> JoinAsync(long playerId, bool createNew = false)
        {
            Store.Fund(playerId, 10_000_000);
            var watch = new RecordingWatch(Time);
            var session = new Session(playerId, ++_lastLogin, "user" + playerId, "player" + playerId);
            _sessions[playerId] = session;
            var join = await Rooms.JoinAsync(new RoomJoinRequest(session, new PoolNumber(_game.GameId, 0, _seats, createNew).Encode(), watch), Ct);
            return (Assert.IsType<RoomJoin.Joined>(join).Binding, watch);
        }

        /// <summary>A person sits down at one table by its id: booked (315), then joined — as a page that taps a table's row.</summary>
        public async Task<(RoomBinding Binding, RecordingWatch Watch)> JoinTableAsync(long playerId, long tableId)
        {
            Store.Fund(playerId, 10_000_000);
            var watch = new RecordingWatch(Time);
            var session = new Session(playerId, ++_lastLogin, "user" + playerId, "player" + playerId);
            _sessions[playerId] = session;
            Assert.IsType<RoomBooking.Booked>(await Rooms.BookAsync(new RoomBookRequest(session, tableId), Ct));
            var join = await Rooms.JoinAsync(new RoomJoinRequest(session, tableId, watch), Ct);
            return (Assert.IsType<RoomJoin.Joined>(join).Binding, watch);
        }

        /// <summary>The person's page comes back to its table on another socket.</summary>
        public async Task<(RoomBinding Binding, RecordingWatch Watch)> RejoinAsync(long playerId, long tableId)
        {
            var watch = new RecordingWatch(Time);
            var session = _sessions[playerId] = _sessions[playerId] with { LoginId = ++_lastLogin };
            var join = await Rooms.JoinAsync(new RoomJoinRequest(session, tableId, watch), Ct);
            return (Assert.IsType<RoomJoin.Joined>(join).Binding, watch);
        }

        /// <summary>The tables of the host now, as the director reads them.</summary>
        public IReadOnlyList<TableLook> Tables() => Directory.Look();

        /// <summary>The admin's rows the last director built reads: a test changes them as the admin page would.</summary>
        public FixedSettings? Settings { get; private set; }

        /// <summary>The game's switch as the host reads it — the tables' and the director's: open unless a test closes it.</summary>
        public bool GameOpen { get; set; } = true;

        /// <summary>The first <paramref name="count"/> bots of the reserve, each with ten million.</summary>
        public void FundBots(int count)
        {
            foreach (var bot in Reserve(count))
            {
                Store.Fund(bot, 10_000_000);
            }
        }

        /// <summary>The director looks, the clock moves, for <paramref name="span"/> of the clock — five minutes of it at a time, each its own run.</summary>
        public async Task RunFor(CardBotDirector director, TimeSpan span)
        {
            var until = Time.GetUtcNow() + span;
            while (Time.GetUtcNow() < until)
            {
                var left = until - Time.GetUtcNow();
                var stretch = Time.GetUtcNow() + (left < TimeSpan.FromMinutes(5) ? left : TimeSpan.FromMinutes(5));
                await RunAsync(director, person: null, () => Time.GetUtcNow() >= stretch, $"{span} of the clock");
            }
        }

        /// <summary>The person leaves the table, as its page's leave does.</summary>
        public async Task<RoomLeave> LeaveAsync(long playerId, RoomBinding binding) =>
            await Rooms.LeaveAsync(new RoomLeaveRequest(_sessions[playerId], binding, binding.TableId), Ct);

        /// <param name="rounds">How many rounds each bot plays at a person's table before it leaves.</param>
        /// <param name="listPeak">The admin's "Hiện ở danh sách bàn": the bots the pools hold; 0 for none.</param>
        /// <param name="reserve">The bots of the reserve: the first three are <see cref="Bots"/>; the test funds them.</param>
        /// <param name="onlyStake">The one stake the bots sit at (the admin's range), or every stake.</param>
        /// <param name="stagePause">The pause before a pool's next staged round: a minute, not the minutes that would cost a test.</param>
        /// <param name="talk">What the bots say at their tables: nothing unless a test gives it.</param>
        public CardBotDirector Director(short botsPerTable, short skill = 2, short rounds = 1, short listPeak = 0, int reserve = 3, long? onlyStake = null, TimeSpan? stagePause = null, ITableStaging? staging = null, int? think = null, CardBotTalk? talk = null)
        {
            var settings = new CardBotSettingsRow(
                (short)_game.GameId, Enabled: true, botsPerTable, JoinMinMs: 500, JoinMaxMs: 500, StakeMin: onlyStake, StakeMax: onlyStake, RoundsMin: rounds, RoundsMax: rounds,
                ThinkMinMs: think ?? 200, ThinkMaxMs: think ?? 400, ArrangeMinMs: 15_000, ArrangeMaxMs: 45_000, skill, DecoyTables: 0, BuyInMinStakes: 20, BuyInMaxStakes: 60,
                LossCap: 500_000, RecoveryMode: 1, RecoveryExit: 0, RecoverWithPeopleOnly: true, ListPeak: listPeak);
            IReadOnlyList<CardBotRow> bots = [.. Reserve(reserve).Select(bot => new CardBotRow(bot, 5_000 + bot, "bot" + bot, "Bot " + bot, 10_000_000))];
            Settings = new FixedSettings([settings]);
            var director = new CardBotDirector(
                Settings,
                new FixedReserve(bots),
                Directory.Look,
                Rooms,
                staging ?? Directory,
                [_game],
                [_botGame],
                // These tests are about tables with their bots at them: the number of a pool moves with the clock (CardBotPresence.InPool), and is tested there.
                new CardBotPresence([_botGame], BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).TimeZone, seats => PoolHolds ?? CardBotPresence.MostAt(seats)),
                () => Directory.TakesSeats,
                _ => GameOpen,
                Time,
                Log,
                stagePause ?? TimeSpan.FromMinutes(1),
                talk);
            _directors.Add(director);
            return director;
        }

        /// <summary>The ids of a reserve of <paramref name="count"/> bots: 2001, 2002, …</summary>
        public static IEnumerable<long> Reserve(int count) => Enumerable.Range(0, count).Select(index => Bots[0] + index);

        /// <summary>
        /// Until <paramref name="done"/>: the director (when there is one) looks every second of the clock, the scripted client
        /// (when there is one) answers what its watch was told, and the clock moves a step at a time — each step once the loops
        /// it woke have run (<see cref="AtRestAsync"/>): a bot reads its clock when the table's frame reaches it, on any machine.
        /// </summary>
        public async Task RunAsync(CardBotDirector? director, ((RoomBinding Binding, RecordingWatch Watch) Seat, ICardBotPlayer Player)? person, Func<bool> done, string what)
        {
            var patience = Stopwatch.StartNew();
            var from = Time.GetUtcNow();
            var until = from + TimeSpan.FromMinutes(10);
            var nextLook = Time.GetUtcNow();
            var read = 0;
            await AtRestAsync(what);
            while (!done())
            {
                if (Time.GetUtcNow() > until || patience.Elapsed > TimeSpan.FromSeconds(60))
                {
                    var limit = Time.GetUtcNow() > until ? "ten minutes of the clock" : "a minute of real time";
                    throw new Xunit.Sdk.XunitException(
                        $"Never: {what} — {limit} gone ({(Time.GetUtcNow() - from).TotalMinutes:N2} min of the clock, {patience.Elapsed.TotalSeconds:N1} s real). "
                        + $"Errors: {string.Join(" | ", Log.Errors)}. {Restless()}");
                }

                if (director is not null && Time.GetUtcNow() >= nextLook)
                {
                    await director.TickAsync(Ct);
                    nextLook = Time.GetUtcNow() + CardBotDirector.Tick;
                }

                if (person is { } scripted)
                {
                    var frames = scripted.Seat.Watch.Frames;
                    for (; read < frames.Count; read++)
                    {
                        scripted.Player.Read((JsonArray)frames[read]);
                    }

                    if (scripted.Player.Want(Time.GetUtcNow()) is { } intent)
                    {
                        Rooms.Command(scripted.Seat.Binding, intent.Command, (JsonObject)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(intent.Body))!);
                        scripted.Player.Sent(intent, Time.GetUtcNow());
                    }
                }

                await AtRestAsync(what);
                Time.Advance(Step);
                Clock.FireDue();
                await AtRestAsync(what);
            }
        }

        /// <summary>
        /// Until the tables and the bots are at rest (<see cref="AtRest"/>). Then the clock may move, and what was told may be
        /// read. A step of a quarter second every 5 ms of real time (as before) ran some fifty times faster than the bots: a seat
        /// the processor came to late read its clock seconds after the frame that woke it, and the slowest bot's think of 12 s
        /// missed the choice's 12.5 s (red on a loaded machine since the test was written). A wait in real time, with patience and
        /// no meaning (StagedClock).
        /// </summary>
        public Task AtRestAsync(string what) =>
            StagedClock.InRealTimeAsync(() => AtRest(), () => $"Never at rest, on the way to: {what}. {Restless()}");

        /// <summary>
        /// The tables and the bots are at rest: every seat of a director that is not gone sleeps on the clock (CardBotSeat.Asleep,
        /// a sleep not yet due) with nothing in its queue; every table has handled all it was sent, and has no deadline come
        /// due; and the seats still sleep the very sleeps they slept before the tables were looked at. The seats twice, around
        /// the tables: a seat that woke meanwhile — sent its table a command and went back to sleep — has a later sleep, and its
        /// table may be at work again (seen: a seat that ran between a look at the tables and a look at the seats, a world "at
        /// rest" while a table wrote to a watch — a test that read it failed with "Collection was modified"; the clock moved
        /// under a bot's leave, which ran out of time, and the bot sat on with its seat gone).
        /// </summary>
        /// <param name="afterTables">A test's hand between the look at the tables and the second look at the seats.</param>
        public bool AtRest(Action? afterTables = null)
        {
            var now = Time.GetUtcNow();
            var slept = new List<(CardBotSeat Seat, long Sleep)>();
            foreach (var seat in LiveSeats())
            {
                if (seat.QueuedFrames > 0 || seat.Asleep is not { } sleep || sleep.Until <= now)
                {
                    return false;
                }

                slept.Add((seat, sleep.Number));
            }

            if (!TablesIdle())
            {
                return false;
            }

            afterTables?.Invoke();

            // A deadline a table set while it was at work, come due now: the table is told, and has work to do.
            if (Clock.FireDue() > 0)
            {
                return false;
            }

            return slept.All(seen => seen.Seat.QueuedFrames == 0 && seen.Seat.Asleep?.Number == seen.Sleep) && LiveSeats().Count() == slept.Count;
        }

        /// <summary>Every table has handled all it was sent.</summary>
        public bool TablesIdle() => Directory.Look().All(look => Directory.Find(look.TableId) is not { Idle: false });

        private IEnumerable<CardBotSeat> LiveSeats() => _directors.SelectMany(director => director.Seats).Where(seat => !seat.Gone);

        private string Restless()
        {
            var now = Time.GetUtcNow();
            var tables = Directory.Look().Where(look => Directory.Find(look.TableId) is { Idle: false }).Select(look => $"{look.TableId} ({Directory.Find(look.TableId)?.Waiting} waiting)");
            var seats = LiveSeats().Select(seat => $"{seat.PlayerId} at {seat.TableId}{(seat.Leaving ? " leaving" : "")}, {seat.QueuedFrames} queued, "
                + (seat.Asleep is { } sleep ? $"sleep {sleep.Number} due in {sleep.Until - now}" : "awake"));
            var live = LiveSeats().Select(seat => seat.PlayerId).ToHashSet();
            var gone = Directory.Look().SelectMany(look => look.Glance.Seated.Where(player => !_sessions.ContainsKey(player) && !live.Contains(player)).Select(player => $"{player} at {look.TableId}"));
            var rounds = Store.Calls.Where(call => call.What == "hold").GroupBy(call => ((HoldRequest)call.Request!).TableId)
                .Select(table => $"{table.Key}: {table.Count()}, the last {Store.StatusOf(table.Last().RoundId)}");
            return $"Tables not idle: [{string.Join(", ", tables)}]; seats live: [{string.Join("; ", seats)}]; bots seated with their seat gone: [{string.Join(", ", gone)}]; "
                + $"rounds by table: [{string.Join("; ", rounds)}]; deadlines pending {Clock.Pending}.";
        }

        public async ValueTask DisposeAsync()
        {
            Directory.Dispose();
            await _stop.CancelAsync();
            _stop.Dispose();
            _meters.Dispose();
        }
    }

    /// <summary>
    /// The tables' source with the rooms' draw fixed: the draw between a held table and one that waits is the one call for a
    /// number below 100 (<see cref="TablePolicy.HeldJoinPercent"/>) — every deal of these games asks for fewer — and
    /// <paramref name="draw"/> answers it; everything else is the cryptographic source's.
    /// </summary>
    private sealed class HeldDraw(int draw) : IRandomSource
    {
        private readonly CryptoRandomSource _cards = new();

        public int NextBelow(int exclusiveUpperBound) => exclusiveUpperBound == 100 ? draw : _cards.NextBelow(exclusiveUpperBound);
    }

    /// <summary>The admin's rows as a test sets them: what the director reads at its next read of the settings.</summary>
    private sealed class FixedSettings(IReadOnlyList<CardBotSettingsRow> rows) : ICardBotSettings
    {
        public IReadOnlyList<CardBotSettingsRow> Rows { get; set; } = rows;

        public Task<IReadOnlyList<CardBotSettingsRow>> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(Rows);
    }

    private sealed class FixedReserve(IReadOnlyList<CardBotRow> rows) : ICardBotReserve
    {
        public Task<IReadOnlyList<CardBotRow>> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(rows);
    }

    /// <summary>The meters of one world of these tests.</summary>
    private sealed class Meters : System.Diagnostics.Metrics.IMeterFactory
    {
        private readonly List<System.Diagnostics.Metrics.Meter> _meters = [];

        public System.Diagnostics.Metrics.Meter Create(System.Diagnostics.Metrics.MeterOptions options)
        {
            var meter = new System.Diagnostics.Metrics.Meter(options);
            _meters.Add(meter);
            return meter;
        }

        public void Dispose()
        {
            foreach (var meter in _meters)
            {
                meter.Dispose();
            }
        }
    }
}
