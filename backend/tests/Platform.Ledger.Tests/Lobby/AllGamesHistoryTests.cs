using Games.Keno.TwentyOfEighty;
using Games.LoDe;
using Games.Slots.MiniPoker;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.LoDe.Md5;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.BatMon;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Keno.TwentyOfEighty;
using Platform.Ledger.Tests.LoDe;
using Platform.Ledger.Tests.Slots;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Ledger.Tests.TamHoa;
using Platform.Infrastructure.Games;
using TaiXiuDice = Games.TaiXiu.Dice;
using TaiXiuSide = Games.TaiXiu.Side;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The generation-B all-games history (<see cref="GameHistory.ReadAllGamesAsync"/>; ticket C, C2a; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.9)
/// against real PostgreSQL, as the runtime role, over rounds played through each game's own store: a line per round of the player's that has
/// ended in the window — the generation-B families Bát Môn, Tam Hoa, Keno 2415 and Lô Đề MD5 among them, and a table-stack card round read
/// from the player's table stack (the lead, C2a Q-A, Q-B) —, each with its game, its number as its game shows it, the stake, the net and the
/// main balance its last movement left; a round in play is none (Q-C), a round voided and refunded a line of its own (C2b,
/// <see cref="AllGamesVoidedHistoryTests"/>); the newest 100, and how many.
/// </summary>
public sealed class AllGamesHistoryTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    /// <summary>Tài: 2 + 5 + 6 = 13.</summary>
    private static readonly TaiXiuDice Thirteen = new(2, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// One player's round of each generation-B family, one after another: each is a line, newest first, with what its own history shows as its
    /// "#" (the counter, the draw's key), the stake that left the main account, the net it moved there and the balance right after it — the
    /// real balance read when the round had just ended. A round refunded is a line, voided (C2b); one still in play is none; another player's
    /// round is none of this player's. The server's own reckoning (the golden board, the big-win mail) counts the four settled rounds alone.
    /// </summary>
    [Fact]
    public async Task Each_generation_b_familys_ended_round_is_one_line_with_its_number_stake_net_and_the_balance_after_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var batMon = await BatMonWorld.CreateAsync(db, Ct);
        var tamHoa = await TamHoaWorld.CreateAsync(db, Ct);
        var keno = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var loDe = await LoDeWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(LoDeMd5Game, open: true, "the tests", "open for the tests", Ct));
        var me = await batMon.Players.PlayerAsync(Funds, Ct);
        var other = await batMon.Players.PlayerAsync(Funds, Ct);
        var history = new GameHistory(db.App);
        var from = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(1);

        // Bát Môn, settled on gates 2, 2, 5, 7 with the X2 cells on 2, 0, 5, 1: gate 2 x4 (10,000 in two bets), gate 4 lost (3,000).
        var batMonLease = await batMon.LeaseAsync(cancellationToken: Ct);
        var batMonRound = await batMon.OpenAsync(batMonLease, Ct);
        await batMon.TakeAsync(batMonRound.Id, me, Ct, (2, 8_000), (4, 3_000));
        await batMon.TakeAsync(batMonRound.Id, me, Ct, (2, 2_000));
        await batMon.TakeAsync(batMonRound.Id, other, Ct, (0, 1_000));
        await batMon.CloseAndSettleOnAsync(batMonLease, batMonRound.Id, [2, 2, 5, 7], [2, 0, 5, 1], Ct);
        await batMon.ShiftAsync(batMonRound.Id, TimeSpan.FromSeconds(18), Ct);
        var afterBatMon = await batMon.BalanceAsync(me.Main, Ct);
        Assert.Equal(Funds + 27_000, afterBatMon);
        // Refunded whole: a line of its own, voided (C2b).
        var batMonRefunded = await batMon.OpenAsync(batMonLease, Ct);
        await batMon.TakeAsync(batMonRefunded.Id, me, Ct, (6, 4_000));
        Assert.True(await batMon.Store.FreezeForVoidAsync(batMonLease, batMonRefunded.Id, Ct));
        Assert.True(await batMon.Store.VoidAsync(batMonLease, batMonRefunded.Id, Ct));

        // Tam Hoa, settled on gate 2: gate 2 10,000 (29,400 back), gate 3 3,000 lost.
        var tamHoaLease = await tamHoa.LeaseAsync(cancellationToken: Ct);
        var tamHoaRound = await tamHoa.OpenAsync(tamHoaLease, Ct);
        await tamHoa.TakeAsync(tamHoaRound.Id, me, Ct, (2, 10_000), (3, 3_000));
        await tamHoa.CloseAndSettleOnAsync(tamHoaLease, tamHoaRound.Id, 2, Ct);
        await tamHoa.PastEndAsync(tamHoaRound.Id, Ct);
        var afterTamHoa = await tamHoa.BalanceAsync(me.Main, Ct);
        Assert.Equal(afterBatMon - 13_000 + 29_400, afterTamHoa);

        // Keno 2415, settled on the twenty highest balls (a total of 1,410: Tài): Tài 10,000.
        var kenoLease = await keno.LeaseAsync(cancellationToken: Ct);
        var kenoRound = await keno.OpenAsync(kenoLease, Ct);
        await keno.TakeAsync(kenoRound.Id, me, TwentyOfEightyBetType.Big, 10_000, Ct);
        await keno.CloseAndSettleOnAsync(kenoLease, kenoRound.Id, [.. Enumerable.Range(61, 20)], Ct);
        var afterKeno = await keno.BalanceAsync(me.Main, Ct);
        Assert.True(afterKeno > afterTamHoa);

        // Lô Đề MD5, stream 3 (minutes): a lô 2 số on "75", 27 numbers of 1,000.
        var loDeLease = await loDe.LeaseAsync(LoDeMd5Game, cancellationToken: Ct);
        var draw = (await new LoDeMd5Store(db.App).OpenAsync(loDeLease, PlanOf(900, "3"), new CryptoRandomSource(), leversOn: false, Ct))!.Draw;
        Assert.True((await loDe.Store.SellAsync(
            new LoDeTicketOrder(Guid.NewGuid(), LoDeMd5Game, draw.Id, me.Id, me.LoginId, LoTwoDigits, ["75"], 1_000, 27_000), Ct)).IsSold);
        // Opened a minute back too: the database's clock is not this process's, and the schedule holds opens_at < closes_at.
        await AsOwnerAsync(
            db,
            $"UPDATE game.lode_draw SET opens_at = now() - interval '1 minute', closes_at = now() - interval '1 second', settles_at = now() - interval '1 second' WHERE id = {draw.Id}");
        Assert.True(await loDe.Store.CloseAsync(loDeLease, draw.Id, chooser: null, Ct));
        Assert.True(await loDe.Store.SettleAsync(loDeLease, draw.Id, Ct));
        var afterLoDe = await loDe.BalanceAsync(me.Main, Ct);

        // Still in play: a Tam Hoa round taking bets.
        var live = await tamHoa.OpenAsync(tamHoaLease, Ct);
        await tamHoa.TakeAsync(live.Id, me, Ct, (1, 1_000));

        var page = await history.ReadAllGamesAsync(me.Id, from, 0, 50, Ct);
        Assert.Equal(5, page.Total);
        Assert.Equal(
            [
                (LedgerReferenceKind.LoDeDraw, draw.Id, LoDeMd5Game, "Lô Đề Siêu Tốc", draw.DrawKey, (string?)"3", 27_000L, afterLoDe - afterKeno, (long?)afterLoDe, HistoryEnd.Settled),
                (LedgerReferenceKind.KenoTwentyOfEightyRound, kenoRound.Id, (short)2415, "Keno", Number(kenoRound.Counter), null, 10_000L, afterKeno - afterTamHoa, afterKeno, HistoryEnd.Settled),
                (LedgerReferenceKind.TamHoaRound, tamHoaRound.Id, (short)602, "Tam Quốc Đại Chiến", Number(tamHoaRound.Counter), null, 13_000L, 16_400L, afterTamHoa, HistoryEnd.Settled),
                (LedgerReferenceKind.BatMonRound, batMonRefunded.Id, (short)601, "Bát Môn", Number(batMonRefunded.Counter), null, 4_000L, 0L, afterBatMon, HistoryEnd.Voided),
                (LedgerReferenceKind.BatMonRound, batMonRound.Id, (short)601, "Bát Môn", Number(batMonRound.Counter), null, 13_000L, 27_000L, afterBatMon, HistoryEnd.Settled),
            ],
            page.Lines.Select(line => (line.Kind, line.Id, line.Game, line.Service, line.Number, line.Line, line.Stake, line.Net, line.BalanceAfter, line.End)));
        Assert.All(page.Lines, line => Assert.StartsWith("Đặt ", line.Played, StringComparison.Ordinal));
        // The draw's line carries its tickets (C2b-2): the one lô 2 số on "75", 1,000 a number at V680's 98, by its sub-mode's name.
        var ticket = Assert.Single(Assert.IsType<LoDeTicketsDetail>(page.Lines[0].Detail).Tickets);
        Assert.Equal(
            (draw.Id, me.Id, (BetKind)LoTwoDigits, 1_000L, 27_000L, 980_000L, "Lô 2 Số"),
            (ticket.Ticket.DrawId, ticket.Ticket.PlayerId, ticket.Ticket.Kind, ticket.Ticket.UnitStake, ticket.Ticket.Cost, ticket.Ticket.Price.RateBp, ticket.CategoryName));
        Assert.Equal(["75"], ticket.Ticket.Numbers);
        Assert.All(page.Lines.Skip(1), line => Assert.Null(line.Detail));

        // The other player: its one Bát Môn loss.
        var theirs = Assert.Single((await history.ReadAllGamesAsync(other.Id, from, 0, 50, Ct)).Lines);
        Assert.Equal((batMonRound.Id, 1_000L, -1_000L), (theirs.Id, theirs.Stake, theirs.Net));

        // The reckoning (Q-B): the four rounds, by their game's name.
        var reckoned = await history.ReadRoundsAsync(me.Id, from, DateTimeOffset.UtcNow + TimeSpan.FromMinutes(1), Ct);
        Assert.Equal(
            [("Bát Môn", 27_000L), ("Tam Quốc Đại Chiến", 16_400L), ("Keno", afterKeno - afterTamHoa), ("Lô Đề Siêu Tốc", afterLoDe - afterKeno)],
            reckoned.Select(round => (round.Service, round.Net)));
    }

    /// <summary>
    /// A table-stack card round (Liêng's model, V050) moves the seats' table stacks, never their main accounts: its line is read from the
    /// player's table stack — the table's stake, the net there, and no main balance after it (the lead, C2a Q-A). The buy-ins are no lines. A
    /// hold-model round is read from the main account, its stake the table's too (not the hold that left the account), its balance after it.
    /// </summary>
    [Fact]
    public async Task A_table_stack_round_is_a_line_of_its_net_on_the_stack_with_the_tables_stake_and_no_balance_after()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var history = new GameHistory(db.App);
        var from = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(1);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        var (round, _) = await world.DealtAsync(table, ann, bob);

        // Dealt, not settled: no line, and the buy-ins are none either.
        Assert.Equal(0, (await history.ReadAllGamesAsync(ann.Id, from, 0, 50, Ct)).Total);

        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.Cards.SettlementOf(round, 10_000, 10_000, -10_000), Ct));
        Assert.Equal(59_800, await world.Cards.StackAsync(ann));

        var line = Assert.Single((await history.ReadAllGamesAsync(ann.Id, from, 0, 50, Ct)).Lines);
        Assert.Equal(
            (LedgerReferenceKind.TableStackRound, round, (short)CardTableStackWorld.Game, Number(round), CardTableStackWorld.Stake, 9_800L, (long?)null),
            (line.Kind, line.Id, line.Game, line.Number, line.Stake, line.Net, line.BalanceAfter));
        var lost = Assert.Single((await history.ReadAllGamesAsync(bob.Id, from, 0, 50, Ct)).Lines);
        Assert.Equal((round, -10_000L, (long?)null), (lost.Id, lost.Net, lost.BalanceAfter));

        // A hold-model round (another database: Tiến Lên's model): from the main account, the table's stake — not the hold that left the
        // account —, the main balance after it.
        await using var holdDb = await fixture.CreateDatabaseAsync();
        var holds = await CardTableWorld.CreateAsync(holdDb);
        var (cho, dan) = (await holds.PlayerAsync(500_000), await holds.PlayerAsync(300_000));
        var (_, held) = await holds.HeldAsync(cho, dan);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await holds.Store.SettleAsync(holds.SettlementOf(held, 7_000, -7_000, 7_000), Ct));
        var holdLine = Assert.Single((await new GameHistory(holdDb.App).ReadAllGamesAsync(cho.Id, from, 0, 50, Ct)).Lines);
        Assert.Equal(
            (LedgerReferenceKind.TableRound, held, 1_000L, -7_000L, (long?)493_000),
            (holdLine.Kind, holdLine.Id, holdLine.Stake, holdLine.Net, holdLine.BalanceAfter));
    }

    /// <summary>
    /// A slot spin is ONE ledger transaction, its stake and its win netted on the main account: a spin that won moved nothing out of it. Its
    /// line's stake is the spin's own bet, read from its row, whether it lost or won (the lead, 2026-12-18) — not what left the account.
    /// </summary>
    [Fact]
    public async Task A_slot_spin_is_a_line_staked_its_own_bet_whether_it_lost_or_won()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var slots = await SlotWorld.CreateAsync(db, Ct);
        var me = await slots.Players.PlayerAsync(Funds, Ct);
        var history = new GameHistory(db.App);
        var from = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(1);

        await slots.OrderAsync(me, MiniPokerMachine.Gid, SlotWorld.NothingHand, Ct);
        var lost = (await slots.SpinAsync(me, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!;
        await slots.OrderAsync(me, MiniPokerMachine.Gid, SlotWorld.QueensHand, Ct);
        var won = (await slots.SpinAsync(me, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!;
        Assert.Equal((0L, 250L, 100L, 100L), (lost.Won, won.Won, lost.TotalBet, won.TotalBet));

        var lines = (await history.ReadAllGamesAsync(me.Id, from, 0, 50, Ct)).Lines;
        Assert.Equal(
            [
                (LedgerReferenceKind.SlotSpin, won.SpinId, MiniPokerMachine.Gid, 100L, 150L, (long?)(Funds + 50)),
                (LedgerReferenceKind.SlotSpin, lost.SpinId, MiniPokerMachine.Gid, 100L, -100L, (long?)(Funds - 100)),
            ],
            lines.Select(line => (line.Kind, line.Id, line.Game, line.Stake, line.Net, line.BalanceAfter)));
    }

    /// <summary>
    /// Unlike the Sunwin popup's, a round that netted to nothing is a line (the client says "Hoà": the lead, plan C Q5); a round whose last
    /// movement is before the window is none; and the history holds the newest 100, a page a slice of them with the same total.
    /// </summary>
    [Fact]
    public async Task A_round_that_netted_nothing_is_a_line_and_the_newest_hundred_in_the_window_are_the_lines()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(Funds, Ct);
        var from = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(1);

        // Alone on Tài: the whole stake comes back by balancing, a net of 0 — wholly refunded (C2b Q2), and nothing staked (ticket 06, item 1).
        var balanced = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(balanced.Id, TaiXiuWorld.Bet(tai, TaiXiuSide.Tai, 3_000)), Ct);
        await world.MakeDueAsync(balanced.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, balanced.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, balanced.Id, Ct));
        Assert.Empty(await history.ReadPageAsync(tai.Id, 0, 50, Ct));
        var drawn = Assert.Single((await history.ReadAllGamesAsync(tai.Id, from, 0, 50, Ct)).Lines);
        Assert.Equal(
            (balanced.Id, (short)100, Number(balanced.Sid), 0L, 0L, (long?)Funds, HistoryEnd.WhollyRefunded),
            (drawn.Id, drawn.Game, drawn.Number, drawn.Stake, drawn.Net, drawn.BalanceAfter, drawn.End));

        // A window that starts after it: nothing.
        Assert.Equal(0, (await history.ReadAllGamesAsync(tai.Id, DateTimeOffset.UtcNow + TimeSpan.FromSeconds(5), 0, 50, Ct)).Total);

        // A hundred more: the newest hundred are the lines, the first round left out.
        var played = new List<long> { balanced.Id };
        for (var i = 0; i < GameHistory.AllGamesMostLines; i++)
        {
            var round = await world.OpenAsync(lease, Ct);
            await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, TaiXiuSide.Tai, 1_000)), Ct);
            await world.MakeDueAsync(round.Id, Ct);
            Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
            Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
            played.Add(round.Id);
        }

        var all = await history.ReadAllGamesAsync(tai.Id, from, 0, 200, Ct);
        Assert.Equal(GameHistory.AllGamesMostLines, all.Total);
        Assert.Equal(played.Skip(1).Reverse(), all.Lines.Select(line => line.Id));
        var tail = await history.ReadAllGamesAsync(tai.Id, from, 95, 5, Ct);
        Assert.Equal(GameHistory.AllGamesMostLines, tail.Total);
        Assert.Equal(played.Skip(1).Take(5).Reverse(), tail.Lines.Select(line => line.Id));
        Assert.Empty((await history.ReadAllGamesAsync(tai.Id, from, 100, 5, Ct)).Lines);
        Assert.Equal(0, (await history.ReadAllGamesAsync(9_999_999, from, 0, 5, Ct)).Total);
    }

    private const short LoDeMd5Game = 2303;

    /// <summary>Lô 2 số: the client's betTypeId 1 (V680, SC:32-56).</summary>
    private const short LoTwoDigits = 1;

    private static string Number(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A draw of the stream (its minutes) of 16 December 2026, open since a second ago.</summary>
    private static LoDeDrawPlan PlanOf(int sequence, string stream)
    {
        var opens = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(1);
        var closes = opens + TimeSpan.FromMinutes(int.Parse(stream, System.Globalization.CultureInfo.InvariantCulture));
        return new LoDeDrawPlan(stream, DrawStreamSchedule.KeyOf(new DateOnly(2026, 12, 16), sequence), new DateOnly(2026, 12, 16), Region.North, opens, closes, closes);
    }

    /// <summary>Runs one row's change as the owner, the triggers off.</summary>
    private static async Task AsOwnerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var change = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await change.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }
}
