using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.CaoRua;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.CaoRua;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.CaoRua.CaoRuaCards;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// Cào Rùa on the generation-B wire (docs/cong/go88/HOP-DONG-CAO-RUA.md §16 R6): the client's gid 15 is 604, on the real Hitclub host
/// over PostgreSQL, a hold of one stake a seat. Three rounds at one table, three seats, each settled on the ledger as §4.4 prices it:
/// a round the best score wins alone, a round two seats tie in and settle by drawing from the stock twice, and a round in which the
/// admin's set hand deals J♥ Q♥ K♥ — the house's bonus of three stakes paid from its capital in the round's own settlement. After
/// each, the card tables' reconciliation clean, every coin where it was, the settlement's entries what the round's rows say, and every
/// 1502 row what the database holds. And the check reads 604's rounds: a coin more paid to a winner is a violation it names.
/// </summary>
public sealed partial class GenerationBTablesOnPostgresTests
{
    /// <summary>The highest of 604's stakes: quick play's, the hold one stake a seat, well within the grant.</summary>
    private const long CaoRuaStake = 50_000;

    /// <summary>The house's capital: the singleton of kind 31 (V002), what the bonus is paid from.</summary>
    private const long HouseCapitalAccount = 8_000_000_000_000_031;

    // Round 1, by ascending seat: 9 (K and 10 count 0), 8, 7 — the first seat wins alone: two stakes, 2 % off what it collected.
    private static readonly string[] CaoRuaPlainHands = ["9s Kd 10c", "5h 3c Jd", "Ah 2d 4s"];

    // Round 2: 8, 8 and 6 — the first two tie and draw from the stock, in the deal's order: 7♥ and 7♦ tie again; A♦ against 9♣,
    // and the second seat wins (A counts 1).
    private static readonly string[] CaoRuaTiedHands = ["4s 4c Qh", "3d 5s Ks", "2h 2c 2s"];
    private const string CaoRuaTiedDraws = "7h 7d Ad 9c";

    // Round 3: the admin's set hand deals the third seat J♥ Q♥ K♥ — Ba Tây, above any score —; the others hold 8 and 7.
    private const string CaoRuaJqkHearts = "Jh Qh Kh";
    private static readonly string[] CaoRuaOtherHands = ["9d 9h Kc", "6d Ac Qd"];

    /// <summary>
    /// Three players quick-play gid 15 — <c>ri</c> names it, the highest stake, nine seats — and play three rounds, each seat turning
    /// its three cards over (1504): the round ends a second after the last. Round 1, won alone. Round 2, a tie the stock settles in two
    /// rounds of drawing (<c>acps</c>). Round 3: the admin sets J♥ Q♥ K♥ for the third player (the levers read with sign-up closed, the
    /// lab gate): the frame BUILDS the deal around it, the override is stamped applied to that round and the deal written down as
    /// steered; the third seat wins and the house pays it three stakes from its capital, in that round's settlement, no rake on them. Each round
    /// settled as §4.4 prices it, reconciled clean; then a coin more on the last winner's main, a coin less on the capital — the
    /// ledger still balanced — and the reconciliation names that round.
    /// </summary>
    [Fact]
    public async Task Three_rounds_of_cao_rua_from_the_generation_b_lobby_settle_on_the_ledger_and_the_set_jqk_of_hearts_is_paid_from_the_house_capital()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1, levers: true);
        await host.ServeAsync(CaoRuaWire.CanonicalGameId);
        var coins = await CoinsAsync(db);
        SignedIn[] players =
        [
            await host.SignUpAsync("genbcaorua01", "genbcrshow1"), await host.SignUpAsync("genbcaorua02", "genbcrshow2"),
            await host.SignUpAsync("genbcaorua03", "genbcrshow3"),
        ];
        var (ca, _) = await host.CardAsync(players[0]);
        var (cb, _) = await host.CardAsync(players[1]);
        var (cc, _) = await host.CardAsync(players[2]);
        RoomClient[] everybody = [ca, cb, cc];

        // 307 under gid 15 (RC:157-176): the highest stake the grant covers — a hold of one stake —, at the one size; everybody joins.
        await ca.SendAsync(Lobby(TableWire.QuickPlay, CaoRuaWire.GameId));
        var ticket = (JsonObject)(await ca.NextAsync(TableWire.QuickPlay))["ri"]!;
        Assert.Equal(((long)CaoRuaWire.GameId, CaoRuaStake, (long)CaoRuaWire.MaximumPlayers), ((long)ticket["gid"]!, (long)ticket["b"]!, (long)ticket["Mu"]!));
        var pool = (long)ticket["rid"]!;
        var tableId = await JoinAsync(ca, pool);
        foreach (var other in new[] { cb, cc })
        {
            Assert.Equal(tableId, await JoinAsync(other, pool));
        }

        Assert.Equal((short)CaoRuaWire.CanonicalGameId, await db.ScalarAsync<short>($"SELECT game_id FROM game.card_table WHERE id = {tableId}"));
        await GenerationBSlice.UntilAsync(
            async () => await db.ScalarAsync<long>($"SELECT count(*) FROM game.card_seat WHERE table_id = {tableId} AND left_at IS NULL") == 3,
            "The seats' rows were never written.");
        Assert.Equal(
            string.Join(',', players.Select(player => player.PlayerId)),
            await db.ScalarAsync<string>($"SELECT string_agg(player_id::text, ',' ORDER BY seat) FROM game.card_seat WHERE table_id = {tableId} AND left_at IS NULL"));

        // Round 1: 9 wins alone.
        host.CaoRuaDealing.Plan(CaoRuaPlainHands);
        var round = await DealCaoRuaAsync(host, tableId, everybody, CaoRuaPlainHands);
        await RevealCaoRuaAsync(host, tableId, everybody, CaoRuaPlainHands);
        var finished = await CaoRuaSettledAsync(host, round, coins, everybody, players, CaoRuaPlainHands, [9, 8, 7], [2 * CaoRuaStake * 98 / 100, -CaoRuaStake, -CaoRuaStake], housePaid: 0);
        Assert.Equal("[]", finished["acps"]!.ToJsonString());

        // Round 2: a tie the stock settles in two rounds of drawing, each seat still tied drawing in the deal's order.
        await CattePassAsync(host, CaoRuaClock.ResultPhase(0) + TimeSpan.FromSeconds(1), everybody);
        host.CaoRuaDealing.Plan(CaoRuaTiedHands, CaoRuaTiedDraws);
        round = await DealCaoRuaAsync(host, tableId, everybody, CaoRuaTiedHands);
        await RevealCaoRuaAsync(host, tableId, everybody, CaoRuaTiedHands);
        finished = await CaoRuaSettledAsync(host, round, coins, everybody, players, CaoRuaTiedHands, [8, 8, 6], [-CaoRuaStake, 2 * CaoRuaStake * 98 / 100, -CaoRuaStake], housePaid: 0);
        Assert.Equal(
            $$"""[[{"uid":"{{ca.Uid}}","cs":{{C("7h").Code}}},{"uid":"{{cb.Uid}}","cs":{{C("7d").Code}}}],[{"uid":"{{ca.Uid}}","cs":{{C("Ad").Code}}},{"uid":"{{cb.Uid}}","cs":{{C("9c").Code}}}]]""",
            finished["acps"]!.ToJsonString());

        // Round 3: the admin sets J♥ Q♥ K♥ for the third player — a row as the admin page writes it (CardDealAdmin.SetHandAsync) —, and
        // the levers read it. The frame builds the deal around it: the three cards for that seat, every other card drawn.
        var setHand = await db.ScalarAsync<long>(
            $"INSERT INTO game.card_deal_override (game_id, player_id, kind, created_by) VALUES ({CaoRuaWire.CanonicalGameId}, {players[2].PlayerId}, 'named:{CaoRuaGame.JqkHeartsHand}', 'admin:caoruatests') RETURNING id");
        await CattePassAsync(host, CaoRuaClock.ResultPhase(2) + TimeSpan.FromSeconds(1), everybody);
        await host.Services.GetRequiredService<DealLevers>().ReadAsync(Ct);
        host.CaoRuaDealing.PlanAround(CaoRuaJqkHearts, CaoRuaOtherHands);
        string[] built = [.. CaoRuaOtherHands, CaoRuaJqkHearts];
        round = await DealCaoRuaAsync(host, tableId, everybody, built);
        await RevealCaoRuaAsync(host, tableId, everybody, built);
        var bonus = 3 * CaoRuaStake;
        finished = await CaoRuaSettledAsync(host, round, coins, everybody, players, built, [8, 7, CaoRuaWire.ThreeFacesPoints], [-CaoRuaStake, -CaoRuaStake, (2 * CaoRuaStake * 98 / 100) + bonus], bonus);
        Assert.Equal("[]", finished["acps"]!.ToJsonString());

        // What the capital paid, by the card tables' rounds of this table: the bonus, in the last round's settlement alone. Not its
        // balance before and after: the capital is the house's singleton, which Sicbo's bot director tops up from the coin issuance
        // once a minute while it is below its floor (SicboBotDirector, BotFund.TopUpSystemAsync) — the two balances can hold a top-up.
        Assert.Equal(
            $"{round}:{-bonus}",
            await db.ScalarAsync<string>(
                $"""
                SELECT string_agg(t.reference_id || ':' || e.amount, ',' ORDER BY e.id)
                  FROM ledger.entry AS e
                  JOIN ledger.transaction AS t ON t.id = e.transaction_id
                 WHERE e.account_id = {HouseCapitalAccount} AND t.reference_kind = {LedgerReferenceKind.TableRound}
                   AND t.reference_id IN (SELECT id FROM game.card_round WHERE table_id = {tableId})
                """));

        // The set hand spent on that round, and the deal written down as the set hand's: one deal built, the hand dealt.
        await GenerationBSlice.UntilAsync(
            async () => await db.ScalarAsync<long>($"SELECT count(*) FROM game.card_deal_override WHERE id = {setHand} AND status = 2") == 1
                && await db.ScalarAsync<long>($"SELECT count(*) FROM game.card_deal_rigging WHERE round_id = {round}") == 1,
            "The set hand was never stamped applied, or the steered deal never written down.");
        Assert.Equal($"{round}", await db.ScalarAsync<string>($"SELECT applied_round_id::text FROM game.card_deal_override WHERE id = {setHand}"));
        Assert.Equal(
            $"{CaoRuaWire.CanonicalGameId}:2:{setHand}:named:{CaoRuaGame.JqkHeartsHand}:1:true",
            await db.ScalarAsync<string>($"SELECT concat_ws(':', game_id, lever, set_hand_id, goal, candidates, reached::text) FROM game.card_deal_rigging WHERE round_id = {round}"));

        // Three rounds of 604 on the table's rows: each held at one stake a seat, raked 2 % of what its winner collected; the house paid
        // into the last alone.
        Assert.Equal(
            $"604:{CaoRuaStake}:2000:0:2,604:{CaoRuaStake}:2000:0:2,604:{CaoRuaStake}:2000:{bonus}:2",
            await db.ScalarAsync<string>($"SELECT string_agg(concat_ws(':', game_id, hold, rake, house_paid, status), ',' ORDER BY id) FROM game.card_round WHERE table_id = {tableId}"));

        // The check reads 604's rounds: a coin more on the last winner's main account and a coin less on the house's capital, in that
        // round's settlement — the ledger still balanced, every balance still its entries' sum — is that round's postings not being what
        // its rows say, and its winner's balance after it not where the settlement left the main account: that round, nothing else.
        await CorruptCaoRuaAsync(
            db,
            round,
            ($"SELECT id FROM ledger.account WHERE kind = 1 AND owner_id = {players[2].PlayerId} AND asset = 1", 1),
            ($"{HouseCapitalAccount}", -1));
        var report = await CardReconciliationAsync(host);
        Assert.Equal(
            [$"{ReconciliationCheck.CardRoundPostsWhatItsRowsSay}:{round}", $"{ReconciliationCheck.CardRoundRowsAddUp}:{round}"],
            report.Violations.Select(violation => $"{violation.Check}:{violation.Subject}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Every seat says ready (5): the countdown, then the deal — the round held under 604 at one stake a seat, the plan drawn to its
    /// end, and each socket told its own three cards (1500), in the deal's order, with the seats dealt in. The round's id.
    /// </summary>
    private static async Task<long> DealCaoRuaAsync(GenerationBSlice host, long tableId, RoomClient[] seats, string[] hands)
    {
        await host.PastQuietAsync();
        var before = await host.Db.ScalarAsync<long>($"SELECT coalesce(max(id), 0) FROM game.card_round WHERE table_id = {tableId}");
        var deals = seats.Select(seat => seat.Of(CaoRuaWire.Deal).Count).ToList();
        foreach (var seat in seats)
        {
            await seat.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
            await host.SettleAsync(tableId, seats);
        }

        await UntilToldAsync(host, tableId, seats, seats[^1], CaoRuaWire.Deal, deals[^1] + 1);
        var round = await host.Db.ScalarAsync<long>($"SELECT max(id) FROM game.card_round WHERE table_id = {tableId}");
        Assert.True(round > before, $"No round after {before}.");
        Assert.Equal($"{CaoRuaWire.CanonicalGameId},{CaoRuaStake}", await host.Db.ScalarAsync<string>($"SELECT game_id || ',' || hold FROM game.card_round WHERE id = {round}"));
        Assert.Equal(0, host.CaoRuaDealing.Left);
        var dealtIn = string.Join(',', seats.Select(seat => $"\"{seat.Uid}\""));
        for (var at = 0; at < seats.Length; at++)
        {
            Assert.Equal(deals[at] + 1, seats[at].Of(CaoRuaWire.Deal).Count);
            Assert.Equal(
                $$"""{"cmd":1500,"cs":[{{string.Join(',', Codes(hands[at]))}}],"lpi":[{{dealtIn}}],"T":{{CaoRuaWire.RevealMilliseconds}}}""",
                seats[at].Of(CaoRuaWire.Deal)[^1].ToJsonString());
        }

        return round;
    }

    /// <summary>
    /// Each seat turns its three cards over as its page does (1504 <c>{uid, cs}</c>, CardGameCommonRequest.ts:83-102): every socket told
    /// each seat's cards; a second after the last, the round ends and its 1502 is told.
    /// </summary>
    private static async Task RevealCaoRuaAsync(GenerationBSlice host, long tableId, RoomClient[] seats, string[] hands)
    {
        var told = seats.Select(seat => seat.Of(CaoRuaWire.Revealed).Count).ToList();
        var finishes = seats[0].Of(CaoRuaWire.Finish).Count;
        for (var at = 0; at < seats.Length; at++)
        {
            await seats[at].SendAsync(ClientFrames.Room(tableId, CaoRuaWire.Revealed, new JsonObject
            {
                ["uid"] = seats[at].Uid,
                ["cs"] = new JsonArray([.. Codes(hands[at]).Select(code => JsonValue.Create((long)code))]),
            }));
            await host.SettleAsync(tableId, seats);
        }

        for (var at = 0; at < seats.Length; at++)
        {
            Assert.Equal(
                seats.Select((seat, which) => $$"""{"cmd":1504,"uid":"{{seat.Uid}}","cs":[{{string.Join(',', Codes(hands[which]))}}]}"""),
                seats[at].Of(CaoRuaWire.Revealed).Skip(told[at]).Select(frame => frame.ToJsonString()));
        }

        await UntilToldAsync(host, tableId, seats, seats[0], CaoRuaWire.Finish, finishes + 1);
    }

    /// <summary>
    /// The round settled — FIRST the card tables' reconciliation, clean —, then every coin where it was; the round's rake and what the
    /// house paid; each seat's row its hold, its net and the rake it paid (the winner's 2 % of what it collected, none on the bonus);
    /// the settlement's entries what those rows say: each main account its hold and net back, the rake on its pending account, the
    /// bonus off the house's capital, the whole summing to zero; and the last 1502 each socket read: a row a seat, in the deal's order,
    /// its cards, its score, its net and its balance what the database holds. The first socket's.
    /// </summary>
    private static async Task<JsonObject> CaoRuaSettledAsync(
        GenerationBSlice host, long round, long coins, RoomClient[] seats, SignedIn[] players, string[] hands, int[] points, long[] nets, long housePaid)
    {
        Assert.Equal((short)CardRoundStatus.Settled, await host.Db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));
        var report = await CardReconciliationAsync(host);
        Assert.True(report.IsClean, $"The reconciliation after round {round}: {string.Join(" | ", report.Violations.Select(violation => $"{violation.Check}: {violation}"))}");
        Assert.True(report.TransactionsExamined > 0, "The reconciliation read no transaction.");
        Assert.Equal(coins, await CoinsAsync(host.Db));

        var winner = Array.FindIndex(nets, net => net > 0);
        var rake = 2 * CaoRuaStake / 50;
        Assert.Equal($"{rake}:{housePaid}", await host.Db.ScalarAsync<string>($"SELECT rake || ':' || house_paid FROM game.card_round WHERE id = {round}"));
        Assert.Equal(
            string.Join(',', players.Select((player, at) => $"{player.PlayerId}:{CaoRuaStake}:{nets[at]}:{(at == winner ? rake : 0)}")),
            await host.Db.ScalarAsync<string>($"SELECT string_agg(concat_ws(':', player_id, hold, net, rake), ',' ORDER BY seat) FROM game.card_round_seat WHERE round_id = {round}"));

        var settle = $"(SELECT id FROM ledger.transaction WHERE idempotency_key = 'tx:card-settle:{round}')";
        Assert.Equal(
            string.Join(',', nets.Select(net => CaoRuaStake + net)),
            await host.Db.ScalarAsync<string>(
                $"""
                SELECT string_agg(coalesce(e.amount, 0)::text, ',' ORDER BY s.seat)
                  FROM game.card_round_seat AS s
                  JOIN ledger.account AS a ON a.kind = 1 AND a.owner_id = s.player_id AND a.asset = 1
                  LEFT JOIN ledger.entry AS e ON e.account_id = a.id AND e.transaction_id = {settle}
                 WHERE s.round_id = {round}
                """));
        var entries = nets.Count(net => CaoRuaStake + net != 0) + nets.Length + 1 + (housePaid > 0 ? 1 : 0);
        Assert.Equal(
            $"{entries}:0:{-housePaid}",
            await host.Db.ScalarAsync<string>(
                $"SELECT count(*) || ':' || sum(amount) || ':' || coalesce(sum(amount) FILTER (WHERE account_id = {HouseCapitalAccount}), 0) FROM ledger.entry WHERE transaction_id = {settle}"));

        foreach (var socket in seats)
        {
            var rows = new List<string>();
            for (var at = 0; at < players.Length; at++)
            {
                rows.Add(
                    $$"""{"uid":"{{Uid(players[at].PlayerId)}}","cs":[{{string.Join(',', Codes(hands[at]))}}],"tp":{{points[at]}},"mX":{{nets[at]}},"m":{{(await host.MoneyAsync(players[at])).Main}}}""");
            }

            Assert.Equal($"[{string.Join(',', rows)}]", socket.Of(CaoRuaWire.Finish)[^1]["ps"]!.ToJsonString());
        }

        Assert.Empty(host.Logs.Errors);
        return seats[0].Of(CaoRuaWire.Finish)[^1];
    }

    private static Task<ReconciliationReport> CardReconciliationAsync(GenerationBSlice host) =>
        new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, null).RunAsync(Ct);

    // As the owner, the triggers off: a corruption no role could write. The round's settlement moves each account named by its coins
    // — its entry, its running balance and every later entry's (the house's capital may have been topped up since), and the
    // account's balance with it.
    private static async Task CorruptCaoRuaAsync(TestDatabase db, long round, params (string Account, long By)[] moves)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        foreach (var (account, by) in moves)
        {
            await using (var entries = new NpgsqlCommand(
                $"""
                WITH moved AS (
                    SELECT e.account_id, e.account_seq
                      FROM ledger.entry AS e
                      JOIN ledger.transaction AS t ON t.id = e.transaction_id
                     WHERE t.idempotency_key = 'tx:card-settle:{round}' AND e.account_id = ({account}))
                UPDATE ledger.entry AS e
                   SET amount = CASE WHEN e.account_seq = m.account_seq THEN e.amount + {by} ELSE e.amount END,
                       balance_after = e.balance_after + {by}
                  FROM moved AS m
                 WHERE e.account_id = m.account_id AND e.account_seq >= m.account_seq
                """,
                connection,
                transaction))
            {
                Assert.True(await entries.ExecuteNonQueryAsync(Ct) >= 1, $"The settlement of round {round} posts nothing on account {account}.");
            }

            await using var balance = new NpgsqlCommand($"UPDATE ledger.account SET balance = balance + {by} WHERE id = ({account})", connection, transaction);
            Assert.Equal(1, await balance.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }
}
