using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.Cleopatra;
using Games.Slots.Witcher;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// A gamble round (<c>gg</c>, V1055) on real PostgreSQL through the RUNTIME role, played on the first version that offers one,
/// Bí Mật Cleopatra: the wallet moves by the stake and nothing else, no pool is touched, the session, its step and its
/// transaction say the same thing; the same command asked again - on the same socket or a new one - is answered from the step it
/// already made; two rounds racing one win chain instead of gambling it twice; a round whose session id is behind the newest
/// session is refused; and every refusal writes nothing. Each test ends with a reconciliation run the family's checks are silent
/// on.
/// <para>
/// 🔴 What the chain rests on: the round reads the player's NEWEST session of the game inside its own transaction, under the
/// main account's lock, and refuses an id that is not past it (<see cref="Cc30SlotSessionStore.GambleAsync"/>). Take the id test
/// away, or read that session outside the transaction, and <see cref="Two_rounds_racing_one_win_chain_and_neither_gambles_what_the_other_took"/>
/// or <see cref="A_round_behind_the_newest_session_is_refused_as_busy_and_writes_nothing"/> goes red.
/// </para>
/// </summary>
public sealed class Cc30SlotGambleStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000_000;

    /// <summary>The cheapest bet of the ladder: coin 25, twenty coins a spin, so a spin costs 500.</summary>
    private const string Bet = "10";

    private const int LeftHand = 1;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The versions a round's session holds: one step, and that is the whole of it.</summary>
    private static readonly int[] OneStep = [1];

    /// <summary>The checks of the family: what a round must leave as quiet as a spin does.</summary>
    private static readonly ReconciliationCheck[] Family =
    [
        ReconciliationCheck.Cc30SlotStepMovedAsItSays, ReconciliationCheck.Cc30SlotSessionHasOnlyItsSteps,
        ReconciliationCheck.Cc30SlotStepsLeadToTheSession, ReconciliationCheck.Cc30SlotPoolMovesOnlyWithItsSessions,
        ReconciliationCheck.Cc30SlotPoolHoldsItsSeed, ReconciliationCheck.Cc30SlotPoolMovedByItsTier,
    ];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_round_won_or_lost_moves_the_stake_alone_and_its_session_step_and_transaction_agree(bool won)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var flip = new Flip();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, flip, CleopatraGame.Gid);
        var player = await game.Players.PlayerAsync(Funds, Ct);
        var (session, stake) = await WinnerAsync(game, player);
        var wallet = await game.BalanceAsync(player.Main, Ct);
        var house = await game.HouseAsync(Ct);
        var pool = await game.PoolAsync(1, JackpotTier.Grand, Ct);

        flip.Next(won);
        var order = await OrderAsync(game, player, LeftHand);
        var round = (await game.Store.GambleAsync(order, Ct)).Played!;

        Assert.Equal((order.SessionId, 1, PlayCommand.GambleSpin, true), (round.SessionId, round.Version, round.Command, round.Finished));
        Assert.Equal(won ? 2 * stake : 0, round.Won);
        Assert.Equal((null, 0L, 0L), (round.JackpotTier, round.JackpotWon, round.Boost));
        Assert.Equal(won ? wallet + stake : wallet - stake, await game.BalanceAsync(player.Main, Ct));
        Assert.Equal(won ? house - stake : house + stake, await game.HouseAsync(Ct));
        Assert.Equal(pool, await game.PoolAsync(1, JackpotTier.Grand, Ct));

        // The row the round wrote: a session of its own, of one step, finished, staked at what the session before it paid.
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"1|2||{stake}|{(won ? 2 * stake : 0)}|{(short)OutcomeSource.Drawn}"),
            await SessionRowAsync(db, order.SessionId));
        Assert.Equal(OneStep, await game.VersionsAsync(order.SessionId));
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"6|{LeftHand}|{(won ? 2 * stake : 0)}|0"),
            await StepRowAsync(db, order.SessionId, 1));
        Assert.Equal(1L, await game.TransactionsAsync(order.SessionId));
        Assert.Equal(stake, await db.ScalarAsync<long>($"SELECT won FROM game.cc30_slot_session WHERE id = {session}"));
        await AssertReconcilesAsync(db, game);
    }

    /// <summary>
    /// The same round asked twice: on the socket that sent it (the same order), and on a new one, which draws a NEW session id
    /// for the same command id. Both are answered from the step the first attempt made, and the books are untouched.
    /// </summary>
    [Fact]
    public async Task The_same_command_asked_again_on_this_socket_or_a_new_one_is_answered_from_its_step()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var flip = new Flip();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, flip, CleopatraGame.Gid);
        var player = await game.Players.PlayerAsync(Funds, Ct);
        var (_, stake) = await WinnerAsync(game, player);

        flip.Next(won: true);
        var order = await OrderAsync(game, player, LeftHand);
        var first = (await game.Store.GambleAsync(order, Ct)).Played!;
        var wallet = await game.BalanceAsync(player.Main, Ct);
        var sessions = await SessionsAsync(db, player.Id);

        // The very same order, as a retry after a lost answer.
        var again = (await game.Store.GambleAsync(order, Ct)).Played!;
        // A new socket: a new session id and a new public id, the command id the client kept.
        var resocketed = (await game.Store.GambleAsync(
            new Cc30GambleOrder(await game.Store.NextSessionIdAsync(Ct), Guid.NewGuid(), CleopatraGame.Gid, player.Id, player.LoginId, LeftHand, order.CommandId), Ct)).Played!;

        foreach (var answer in new[] { again, resocketed })
        {
            Assert.Equal((first.SessionId, first.Version, first.Won, first.CommandId), (answer.SessionId, answer.Version, answer.Won, answer.CommandId));
            Assert.Equal((PlayCommand.GambleSpin, true), (answer.Command, answer.Finished));
            // The same round, not the same text: what played came straight from the rules, what is read back came through jsonb,
            // which keeps an object's keys in its own order.
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(first.Shown), JsonNode.Parse(answer.Shown)), answer.Shown);
        }

        Assert.Equal(2 * stake, first.Won);
        Assert.Equal(wallet, await game.BalanceAsync(player.Main, Ct));
        Assert.Equal(sessions, await SessionsAsync(db, player.Id));
        Assert.Equal(1, await game.TransactionsAsync(first.SessionId));
        await AssertReconcilesAsync(db, game);
    }

    /// <summary>
    /// Two rounds of their own command ids let go at one win. The main account's lock puts them in a line, and each reads the
    /// newest session under it: the second follows the FIRST ROUND, not the win, so no win is staked twice. The second is
    /// refused outright when its own id is behind the round that beat it, or when that round lost and left nothing.
    /// </summary>
    [Fact]
    public async Task Two_rounds_racing_one_win_chain_and_neither_gambles_what_the_other_took()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var flip = new Flip();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, flip, CleopatraGame.Gid);
        var player = await game.Players.PlayerAsync(Funds, Ct);
        var (session, stake) = await WinnerAsync(game, player);
        var wallet = await game.BalanceAsync(player.Main, Ct);

        // Both hands win, so a round that follows the other has something to stake: the chain is what is being read, not the draw.
        flip.Always(won: true);
        var first = await OrderAsync(game, player, LeftHand);
        var second = await OrderAsync(game, player, LeftHand);
        var both = await Task.WhenAll(game.Store.GambleAsync(first, Ct), game.Store.GambleAsync(second, Ct));

        // Whatever the order they ran in, the rounds that were written are a CHAIN: each staked what the session before it paid.
        var rounds = await RoundsAsync(db, player.Id);
        Assert.NotEmpty(rounds);
        Assert.All(rounds, round => Assert.Contains(round.Id, new[] { first.SessionId, second.SessionId }));
        var paid = stake;
        var moved = 0L;
        var before = session;
        foreach (var (id, bet, win) in rounds)
        {
            Assert.True(id > before, "A round is written after the session it follows.");
            Assert.Equal(paid, bet);
            Assert.Equal(2 * bet, win);
            moved += win - bet;
            (before, paid) = (id, win);
        }

        // The one that did not write a round was refused, and refused for a reason of the race.
        foreach (var refused in both.Where(r => r.Played is null || rounds.All(x => x.Id != r.Played.SessionId)))
        {
            Assert.Contains(refused.Refusal, new Cc30SlotRefusal?[] { Cc30SlotRefusal.Busy, Cc30SlotRefusal.OutOfTurn });
        }

        Assert.Equal(wallet + moved, await game.BalanceAsync(player.Main, Ct));
        foreach (var (id, _, _) in rounds)
        {
            Assert.Equal(1L, await game.TransactionsAsync(id));
        }
        await AssertReconcilesAsync(db, game);
    }

    /// <summary>
    /// A round whose session id was drawn before another round of the same player committed: writing it would bury the row the
    /// next round reads, and let the same win be staked again. It is refused and writes nothing.
    /// </summary>
    [Fact]
    public async Task A_round_behind_the_newest_session_is_refused_as_busy_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var flip = new Flip();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, flip, CleopatraGame.Gid);
        var player = await game.Players.PlayerAsync(Funds, Ct);
        await WinnerAsync(game, player);

        // Two ids in hand, the older played second: the client that drew it lost the race.
        var older = await game.Store.NextSessionIdAsync(Ct);
        var newer = await game.Store.NextSessionIdAsync(Ct);
        Assert.True(older < newer);
        flip.Next(won: true);
        Assert.NotNull((await game.Store.GambleAsync(new Cc30GambleOrder(newer, Guid.NewGuid(), CleopatraGame.Gid, player.Id, player.LoginId, LeftHand, Cc30SlotWorld.NewCommandId()), Ct)).Played);
        var wallet = await game.BalanceAsync(player.Main, Ct);
        var sessions = await SessionsAsync(db, player.Id);

        var stale = new Cc30GambleOrder(older, Guid.NewGuid(), CleopatraGame.Gid, player.Id, player.LoginId, LeftHand, Cc30SlotWorld.NewCommandId());
        Assert.Equal(Cc30SlotRefusal.Busy, (await game.Store.GambleAsync(stale, Ct)).Refusal);

        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_session WHERE id = {older}"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_step WHERE command_id = '{stale.CommandId}'"));
        Assert.Equal(0L, await game.TransactionsAsync(older));
        Assert.Equal(wallet, await game.BalanceAsync(player.Main, Ct));
        Assert.Equal(sessions, await SessionsAsync(db, player.Id));
        await AssertReconcilesAsync(db, game);
    }

    /// <summary>
    /// Every door the round is turned away at writes nothing at all: a session still waiting for its next step, a session that
    /// paid nothing, a chain whose five rounds are spent, a wallet short of the stake, a closed game, and a version of the family
    /// that offers no gamble.
    /// </summary>
    [Fact]
    public async Task A_round_refused_writes_nothing_whichever_door_turns_it_away()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var flip = new Flip();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, flip, CleopatraGame.Gid);
        var switches = new GameSwitchStore(db.App);

        // A session still waiting: the free game it opened is what the client should be playing.
        var waiting = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(waiting, CleopatraOrders.FreeGame, null);
        Assert.False((await game.SpinAsync(waiting, Bet, Ct)).Finished);
        await AssertRefusedAsync(db, game, waiting, Cc30SlotRefusal.SessionOpen);

        // A session that paid nothing: there is nothing to stake.
        var empty = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(empty, CleopatraOrders.Nothing, null);
        Assert.Equal(0L, (await game.SpinAsync(empty, Bet, Ct)).SessionWon);
        await AssertRefusedAsync(db, game, empty, Cc30SlotRefusal.OutOfTurn);

        // A player who has never played the game at all.
        await AssertRefusedAsync(db, game, await game.Players.PlayerAsync(Funds, Ct), Cc30SlotRefusal.NoSession);

        // Five rounds won, and the sixth is not offered.
        var chained = await game.Players.PlayerAsync(Funds, Ct);
        await WinnerAsync(game, chained);
        flip.Always(won: true);
        for (var round = 1; round <= CleopatraGame.GambleRounds; round++)
        {
            Assert.NotNull((await game.Store.GambleAsync(await OrderAsync(game, chained, LeftHand), Ct)).Played);
        }

        await AssertRefusedAsync(db, game, chained, Cc30SlotRefusal.OutOfTurn);

        // A wallet short of the stake: the win was spent elsewhere before the round was asked for.
        var poor = await game.Players.PlayerAsync(Funds, Ct);
        var (_, stake) = await WinnerAsync(game, poor);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var left = await game.BalanceAsync(poor.Main, Ct) - stake + 1;
        Assert.Equal(
            PostingStatus.Applied,
            (await db.Ledger.PostAsync(
                LedgerCommand.Create(IdempotencyKey.From("test:cc30slot-gamble-drain:1"), TransactionKind.Transfer, [new Posting(poor.Main, -left), new Posting(house, left)]),
                Ct)).Status);
        Assert.Equal(stake - 1, await game.BalanceAsync(poor.Main, Ct));
        await AssertRefusedAsync(db, game, poor, Cc30SlotRefusal.InsufficientFunds);

        // The switch closed while the player sat on a win.
        var shut = await game.Players.PlayerAsync(Funds, Ct);
        await WinnerAsync(game, shut);
        Assert.NotNull(await switches.SetAsync(CleopatraGame.Gid, open: false, "the tests", null, Ct));
        await AssertRefusedAsync(db, game, shut, Cc30SlotRefusal.GameClosed);
        Assert.NotNull(await switches.SetAsync(CleopatraGame.Gid, open: true, "the tests", null, Ct));

        // A version of the family with no gamble at all: the Witcher takes no gg, however the command is shaped.
        var elsewhere = await game.Players.PlayerAsync(Funds, Ct);
        var witcher = new Cc30GambleOrder(
            await game.Store.NextSessionIdAsync(Ct), Guid.NewGuid(), WitcherGame.Gid, elsewhere.Id, elsewhere.LoginId, LeftHand, Cc30SlotWorld.NewCommandId());
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await game.Store.GambleAsync(witcher, Ct)).Refusal);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_session WHERE id = {witcher.SessionId}"));

        await AssertReconcilesAsync(db, game);
    }

    /// <summary>A round the player is refused, and the proof that the refusal left the books and the tables as they were.</summary>
    private static async Task AssertRefusedAsync(TestDatabase db, Cc30SlotWorld game, TestPlayer player, Cc30SlotRefusal expected)
    {
        var wallet = await game.BalanceAsync(player.Main, Ct);
        var house = await game.HouseAsync(Ct);
        var sessions = await SessionsAsync(db, player.Id);
        var transactions = await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {(short)LedgerReferenceKind.Cc30SlotSession}");

        var order = await OrderAsync(game, player, LeftHand);
        Assert.Equal(expected, (await game.Store.GambleAsync(order, Ct)).Refusal);

        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_session WHERE id = {order.SessionId}"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_step WHERE command_id = '{order.CommandId}'"));
        Assert.Equal(sessions, await SessionsAsync(db, player.Id));
        Assert.Equal(wallet, await game.BalanceAsync(player.Main, Ct));
        Assert.Equal(house, await game.HouseAsync(Ct));
        Assert.Equal(transactions, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {(short)LedgerReferenceKind.Cc30SlotSession}"));
    }

    /// <summary>A session of the game that is over and paid something: what a round follows. Returns it and what it left to stake.</summary>
    private static async Task<(long Session, long Stake)> WinnerAsync(Cc30SlotWorld game, TestPlayer player)
    {
        await game.OrderAsync(player, CleopatraOrders.Jackpot, JackpotTier.Grand);
        var spin = await game.SpinAsync(player, Bet, Ct);
        var steps = await game.PlayOutAsync(player, 0, Ct);
        var last = steps.Count > 0 ? steps[^1] : spin;
        Assert.True(last.Finished, "The free game the jackpot order opened is played out.");
        Assert.True(last.SessionWon > 0, "A session that pops the jackpot pays something.");
        return (spin.SessionId, last.SessionWon);
    }

    private static async Task<Cc30GambleOrder> OrderAsync(Cc30SlotWorld game, TestPlayer player, int option) =>
        new(await game.Store.NextSessionIdAsync(Ct), Guid.NewGuid(), CleopatraGame.Gid, player.Id, player.LoginId, option, Cc30SlotWorld.NewCommandId());

    /// <summary>version|status|next_command|total_bet|won|outcome_from of a session row.</summary>
    private static Task<string> SessionRowAsync(TestDatabase db, long id) => db.ScalarAsync<string>(
        $"SELECT version || '|' || status || '|' || coalesce(next_command::text, '') || '|' || total_bet || '|' || won || '|' || outcome_from FROM game.cc30_slot_session WHERE id = {id}");

    /// <summary>command|argument|won|contribution of a step row.</summary>
    private static Task<string> StepRowAsync(TestDatabase db, long sessionId, int version) => db.ScalarAsync<string>(
        $"SELECT command || '|' || argument || '|' || won || '|' || contribution FROM game.cc30_slot_step WHERE session_id = {sessionId} AND version = {version}");

    /// <summary>The player's sessions of every game, as ids: what a refusal must leave alone.</summary>
    private static Task<string> SessionsAsync(TestDatabase db, long playerId) => db.ScalarAsync<string>(
        $"SELECT coalesce(string_agg(id::text, ',' ORDER BY id), '') FROM game.cc30_slot_session WHERE player_id = {playerId}");

    /// <summary>The player's gamble rounds, oldest first: a round is a session whose one step carries command 6.</summary>
    private static async Task<List<(long Id, long Bet, long Won)>> RoundsAsync(TestDatabase db, long playerId)
    {
        var rows = await db.ScalarAsync<string>(
            $"""
            SELECT coalesce(string_agg(s.id || ':' || s.total_bet || ':' || s.won, ',' ORDER BY s.id), '')
              FROM game.cc30_slot_session AS s
             WHERE s.player_id = {playerId} AND EXISTS (SELECT 1 FROM game.cc30_slot_step AS t WHERE t.session_id = s.id AND t.command = 6)
            """);
        return rows.Length == 0
            ? []
            : [.. rows.Split(',').Select(row => row.Split(':')).Select(parts => (long.Parse(parts[0], CultureInfo.InvariantCulture), long.Parse(parts[1], CultureInfo.InvariantCulture), long.Parse(parts[2], CultureInfo.InvariantCulture)))];
    }

    /// <summary>Every transaction of the family sums to zero, and the family's own checks have nothing to say.</summary>
    private static async Task AssertReconcilesAsync(TestDatabase db, Cc30SlotWorld game)
    {
        Assert.True(await game.AssertBooksBalanceAsync() > 0);
        var report = await new LedgerReconciler(
                db.App,
                new OutboxMonitor(db.App),
                Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                NullLogger<LedgerReconciler>.Instance)
            .RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(report));
    }

    /// <summary>
    /// The draws of the rounds. Every spin before a round is drawn as it always is; a coin flip the test has asked for
    /// (<see cref="ICc30SlotGamble"/> draws one below two, and nothing else of this family does) comes out as the test said.
    /// Thread-safe: two rounds race in one test.
    /// </summary>
    private sealed class Flip : IRandomSource
    {
        private readonly CryptoRandomSource _real = new();
        private readonly Lock _gate = new();
        private int? _once;
        private int? _always;

        /// <summary>The next coin flip, and only the next one.</summary>
        public void Next(bool won)
        {
            lock (_gate)
            {
                _once = won ? 0 : 1;
            }
        }

        /// <summary>Every coin flip from here on.</summary>
        public void Always(bool won)
        {
            lock (_gate)
            {
                (_once, _always) = (null, won ? 0 : 1);
            }
        }

        public int NextBelow(int exclusiveMax)
        {
            lock (_gate)
            {
                if (exclusiveMax == 2)
                {
                    if (_once is { } once)
                    {
                        _once = null;
                        return once;
                    }

                    if (_always is { } always)
                    {
                        return always;
                    }
                }

                return _real.NextBelow(exclusiveMax);
            }
        }
    }
}
