using System.Collections.Immutable;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// A <see cref="CardTableWorld"/> with a game of the TABLE STACK (docs/THIET-KE-VI-BAN.md, V050): its switch open and its
/// row in <c>game.card_game</c> with money model 2, as a game's own migration writes them (Liêng's is V060). The game id
/// is the tests' own — no game of the platform will ever take it.
/// </summary>
internal sealed class CardTableStackWorld
{
    public const int Game = 905;
    public const long Stake = 1_000;

    /// <summary>What a sitting with no chips buys at least: Liêng's mMBI, 10 stakes.</summary>
    public const long Least = 10 * Stake;

    /// <summary>What a sitting may hold at most: Liêng's MMBI, 100 stakes.</summary>
    public const long Most = 100 * Stake;

    private CardTableStackWorld(CardTableWorld cards) => Cards = cards;

    public CardTableWorld Cards { get; }

    public TestDatabase Db => Cards.Db;

    public CardTableStore Store => Cards.Store;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<CardTableStackWorld> CreateAsync(TestDatabase db, TimeProvider? time = null)
    {
        var cards = await CardTableWorld.CreateAsync(db, time: time);
        await cards.AsOwnerAsync(
            $"""
            INSERT INTO game.game_switch (game_id, open, changed_at, changed_by) VALUES ({Game}, true, now(), 'the tests');
            INSERT INTO game.card_game (game_id, money_model) VALUES ({Game}, {(short)CardMoneyModel.TableStack});
            """);
        return new CardTableStackWorld(cards);
    }

    public Task<TestPlayer> PlayerAsync(long funds = CardTableWorld.Funds) => Cards.PlayerAsync(funds);

    /// <summary>The operator's command on the stack game's switch, as the worker runs it.</summary>
    public async Task SwitchAsync(bool open) =>
        Assert.NotNull(await new GameSwitchStore(Db.App).SetAsync(Game, open, "the operator", null, Ct));

    /// <summary>A table of the stack game with these players seated at places 0, 1, 2…: the table and each sitting's row.</summary>
    public async Task<(long Table, ImmutableArray<long> Rows)> TableOfAsync(params TestPlayer[] players)
    {
        var table = await Cards.TableAsync(seats: Math.Max(2, players.Length), stake: Stake, game: Game);
        var rows = ImmutableArray.CreateBuilder<long>();
        for (var seat = 0; seat < players.Length; seat++)
        {
            rows.Add(await Cards.SitAsync(table, seat, players[seat]));
        }

        return (table, rows.ToImmutable());
    }

    public BuyInRequest BuyInOf(long table, long row, int seat, TestPlayer player, int number, long amount) =>
        new(Cards.Host, table, Game, row, seat, player.Id, number, amount, Least, Most);

    /// <summary>A buy-in that must apply: what it answered.</summary>
    public async Task<BoughtIn> BuyAsync(long table, long row, int seat, TestPlayer player, int number, long amount) =>
        Assert.IsType<MoneyOutcome<BoughtIn, BuyInRefusal>.Applied>(await Store.BuyInAsync(BuyInOf(table, row, seat, player, number, amount), Ct)).Value;

    /// <summary>The deal of a round for the players at places 0, 1, 2…: each must have a stake of chips at least.</summary>
    public HoldRequest DealOf(long roundId, long tableId, params TestPlayer[] players) =>
        new(Cards.Host, roundId, tableId, Game, Stake, Hold: Stake, CardTableWorld.Rate, RulesVersion: 1, """{"opening":false}""",
            [.. players.Select((player, seat) => new HeldSeat(seat, player.Id, player.LoginId))], CardMoneyModel.TableStack);

    /// <summary>A round of these players, dealt: its id and what each seat brought.</summary>
    public async Task<(long RoundId, HeldRound Held)> DealtAsync(long tableId, params TestPlayer[] players)
    {
        var round = await Cards.RoundIdAsync();
        var held = Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await Store.HoldAsync(DealOf(round, tableId, players), Ct));
        return (round, held.Value);
    }

    /// <summary>The ledger transactions of a round of the table stack (reference kind 9), by kind, in order.</summary>
    public async Task<ImmutableArray<TransactionKind>> TransactionsOfAsync(long roundId) => await KindsAsync(LedgerReferenceKind.TableStackRound, roundId);

    /// <summary>The ledger transactions of a sitting (reference kind 10): its buy-ins and its cash-out, in order.</summary>
    public async Task<ImmutableArray<TransactionKind>> TransactionsOfSittingAsync(long seatRowId) => await KindsAsync(LedgerReferenceKind.CardSeat, seatRowId);

    /// <summary>Each seat of a round as its row has it: "seat:hold:net:rake:balance_after:chips_after", by seat.</summary>
    public Task<string> SeatsOfAsync(long roundId) =>
        Db.ScalarAsync<string>(
            $"""
            SELECT string_agg(concat_ws(':', seat, hold, coalesce(net::text, '-'), coalesce(rake::text, '-'), coalesce(balance_after::text, '-'), coalesce(chips_after::text, '-')), ',' ORDER BY seat)
              FROM game.card_round_seat WHERE round_id = {roundId}
            """);

    public Task<short> ModelOfAsync(long roundId) => Db.ScalarAsync<short>($"SELECT money_model FROM game.card_round WHERE id = {roundId}");

    public Task<bool> OpenAsync(long seatRowId) => Db.ScalarAsync<bool>($"SELECT left_at IS NULL FROM game.card_seat WHERE id = {seatRowId}");

    private async Task<ImmutableArray<TransactionKind>> KindsAsync(short referenceKind, long id)
    {
        var kinds = ImmutableArray.CreateBuilder<TransactionKind>();
        await using var command = Db.Admin.CreateCommand("SELECT kind FROM ledger.transaction WHERE reference_kind = $1 AND reference_id = $2 ORDER BY id");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = referenceKind });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            kinds.Add((TransactionKind)reader.GetInt16(0));
        }

        return kinds.ToImmutable();
    }
}
