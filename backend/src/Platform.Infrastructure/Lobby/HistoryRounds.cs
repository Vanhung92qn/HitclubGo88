using System.Globalization;
using System.Text;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Live.Money;
using Games.Slots;
using BaccaratCard = Games.Baccarat.Card;
using BaccaratCoup = Games.Baccarat.Coup;
using BaccaratGates = Games.Baccarat.Gates;
using BaccaratOutcome = Games.Baccarat.OutcomeClass;
using QilinBoard = Games.Qilin.Board;
using QilinDice = Games.Qilin.Dice;
using RongHoCard = Games.RongHo.Card;
using RongHoCoup = Games.RongHo.Coup;
using RongHoGates = Games.RongHo.Gates;
using RouletteGateGroup = Games.Roulette.GateGroup;
using RouletteGates = Games.Roulette.Gates;
using SicboGateKind = Games.Sicbo.GateKind;
using SicboGates = Games.Sicbo.Gates;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// A round a player played that has ended, as its history line tells it (docs/HOP-DONG-TAI-KHOAN-SANH.md §2): the client's own
/// sample — "#XD4426407 - Đặt Lẻ(100), Kết quả : Sấp đôi, Thua 100" (base-popup/data/prefabs/popup/gameHistoryPopup.prefab) —
/// in the words each game uses for its doors and results.
/// </summary>
/// <param name="Code">The round as the line names it: the game's two letters and its round number ("XD4426407").</param>
/// <param name="Played">What the player put in: "Đặt Lẻ(100)", or a card table's "Cược bàn 1,000".</param>
/// <param name="Result">The round's result in its game's words; null when the game shows none (a card table).</param>
/// <param name="Net">What the round moved on the player's main account, all of it (the ledger's, filled in by the reader).</param>
internal sealed record PlayedRound(RoundRef Ref, string Service, string Code, string Played, string? Result, long Net)
{
    public string Describe()
    {
        var text = new StringBuilder();
        text.Append('#').Append(Code).Append(" - ").Append(Played);
        if (Result is not null)
        {
            text.Append(", Kết quả : ").Append(Result);
        }

        return text.Append(", ").Append(Net > 0 ? "Thắng " : "Thua ").Append(HistoryWords.Money(Math.Abs(Net))).ToString();
    }
}

/// <summary>What the rounds of each game family say of a player: one read per family, for the rounds the history shows.</summary>
internal static class HistoryRounds
{
    // The tables with the seventh gate, "Sấp Đôi": Tứ Linh's Hoa Chu Tước 1 and Hải Huyền Vũ 2 (XocDiaTuLinhOptions.Production;
    // Hoàng Kim Long 0 and Phong Bạch Hổ 3 have six). Xóc Đĩa thường has six (XocDiaClassicWire.Gates). The client names a
    // two-white result "Sấp Đôi" only where the gate is there (XocDiaFullScreenGameView.ts:717; XocDiaTuLinhGameView.ts:886-903).
    private const short TuLinhGame = 14;
    private static readonly HashSet<short> TuLinhRoomsWithDoublePair = [1, 2];

    /// <summary>The rounds of <paramref name="rounds"/> that have ended with a result, with what the player bet in them; no net yet.</summary>
    public static async Task<List<PlayedRound>> ReadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long playerId,
        IReadOnlyCollection<RoundRef> rounds,
        ILiveRulesCatalog liveRules,
        CancellationToken cancellationToken)
    {
        var played = new List<PlayedRound>();
        foreach (var family in rounds.GroupBy(round => round.Kind))
        {
            var ids = family.Select(round => round.Id).Distinct().ToArray();
            switch (family.Key)
            {
                case LedgerReferenceKind.GameRound:
                    played.AddRange(await TaiXiuAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.SicboRound:
                    played.AddRange(await SicboAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.BauCuaRound:
                    played.AddRange(await BauCuaAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.XocDiaRound:
                    played.AddRange(await XocDiaAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.RongHoRound:
                    played.AddRange(await RongHoAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.AviatorRound:
                    played.AddRange(await AviatorAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.SunRongRound:
                    played.AddRange(await SunRongAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.QilinRound:
                    played.AddRange(await QilinAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.BaccaratRound:
                    played.AddRange(await BaccaratAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.SlotSpin:
                    played.AddRange(await SlotsAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.SlotGamble:
                    played.AddRange(await GamblesAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.TrenDuoiSession:
                    played.AddRange(await TrenDuoiAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.Cc30SlotSession:
                    played.AddRange(await Cc30SlotsAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.BanCaSession:
                    played.AddRange(await BanCaAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.RouletteRound:
                    played.AddRange(await RouletteAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.BlackjackRound:
                    played.AddRange(await BlackjackAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.XengRound:
                    played.AddRange(await XengAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.KenoRound:
                    played.AddRange(await KenoAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.XiDachRound:
                    played.AddRange(await XiDachAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.ChanRound:
                    played.AddRange(await ChanAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.CoUpRound:
                    played.AddRange(await CoUpAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.LiveRound:
                    played.AddRange(await LiveAsync(connection, transaction, playerId, ids, liveRules, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.TableRound:
                    played.AddRange(await CardTablesAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.JackpotPop:
                    played.AddRange(await JackpotPopsAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
            }
        }

        return played;
    }

    // Tài Xỉu (game.round): settled rounds — a void refunds every stake, and nets to nothing.
    private static async Task<List<PlayedRound>> TaiXiuAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rounds = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.sid, r.die1, r.die2, r.die3, p.side, p.stake, coalesce(p.refund, 0)
              FROM game.round AS r
              JOIN game.round_player AS p ON p.round_id = r.id AND p.player_id = $2
             WHERE r.id = ANY($1) AND r.status = 3
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var dice = new[] { reader.GetInt16(3), reader.GetInt16(4), reader.GetInt16(5) };
            var refund = reader.GetInt64(8);
            var played = "Đặt " + HistoryWords.TaiXiuSide(reader.GetInt16(6)) + "(" + HistoryWords.Money(reader.GetInt64(7)) + ")"
                + (refund > 0 ? ", Hoàn " + HistoryWords.Money(refund) : "");
            // TaiXiuBetHistoryItemView.ts:98-100: "5-3-6(Tài)", Tài above 10.
            var result = string.Join('-', dice) + "(" + (dice.Sum(die => die) > 10 ? "Tài" : "Xỉu") + ")";
            rounds.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.GameRound, reader.GetInt64(0)),
                HistoryWords.ServiceOf(reader.GetInt16(1)),
                "TX" + Number(reader.GetInt64(2)),
                played,
                result,
                0));
        }

        return rounds;
    }

    // Sicbo (game.sicbo_round, gid 407): the player's bets summed per gate.
    private static async Task<List<PlayedRound>> SicboAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.gn, 0::smallint, ARRAY[r.die1, r.die2, r.die3]::smallint[], b.gate, sum(b.amount)::bigint
              FROM game.sicbo_round AS r
              JOIN game.sicbo_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND r.status = 3
             GROUP BY r.id, r.game_id, r.gn, r.die1, r.die2, r.die3, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round => new PlayedRound(
            new RoundRef(LedgerReferenceKind.SicboRound, round.Id),
            HistoryWords.ServiceOf(round.Game),
            "SB" + Number(round.Number),
            Played(round, HistoryWords.SicboGate),
            HistoryWords.SicboResult(round.Faces),
            0))];
    }

    // Bầu Cua (game.baucua_round: Lộc Thú 16, thường 12).
    private static async Task<List<PlayedRound>> BauCuaAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.gn, 0::smallint, ARRAY[r.die1, r.die2, r.die3]::smallint[], b.gate, sum(b.amount)::bigint
              FROM game.baucua_round AS r
              JOIN game.baucua_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND r.status = 3
             GROUP BY r.id, r.game_id, r.gn, r.die1, r.die2, r.die3, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round => new PlayedRound(
            new RoundRef(LedgerReferenceKind.BauCuaRound, round.Id),
            HistoryWords.ServiceOf(round.Game),
            "BC" + Number(round.Number),
            Played(round, HistoryWords.BauCuaAnimal),
            // BauCuaController.ts:674-678: the three animals, joined by a comma, no space.
            string.Join(',', round.Faces.Select(HistoryWords.BauCuaAnimal)),
            0))];
    }

    // Xóc Đĩa (game.xocdia_round: Tứ Linh 14 in four rooms, thường 9).
    private static async Task<List<PlayedRound>> XocDiaAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.gn, r.room, ARRAY[r.coin1, r.coin2, r.coin3, r.coin4]::smallint[], b.gate, sum(b.amount)::bigint
              FROM game.xocdia_round AS r
              JOIN game.xocdia_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND r.status = 3
             GROUP BY r.id, r.game_id, r.gn, r.room, r.coin1, r.coin2, r.coin3, r.coin4, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round => new PlayedRound(
            new RoundRef(LedgerReferenceKind.XocDiaRound, round.Id),
            HistoryWords.ServiceOf(round.Game),
            "XD" + Number(round.Number),
            Played(round, HistoryWords.XocDiaDoor),
            HistoryWords.XocDiaResult(
                whiteCount: round.Faces.Count(face => face == 1),
                doublePairOffered: round.Game == TuLinhGame && TuLinhRoomsWithDoublePair.Contains(round.Room)),
            0))];
    }

    // Rồng Hổ (game.rongho_round: 507): the gates bet, and the gates the two cards won.
    private static async Task<List<PlayedRound>> RongHoAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.gn, 0::smallint, ARRAY[r.dragon_card, r.tiger_card]::smallint[], b.gate, sum(b.amount)::bigint
              FROM game.rongho_round AS r
              JOIN game.rongho_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND r.status = 3
             GROUP BY r.id, r.game_id, r.gn, r.dragon_card, r.tiger_card, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round => new PlayedRound(
            new RoundRef(LedgerReferenceKind.RongHoRound, round.Id),
            HistoryWords.ServiceOf(round.Game),
            "RH" + Number(round.Number),
            Played(round, HistoryWords.RongHoGate),
            // RHViewController.ts:707-711: the gates the round won, by name, joined by ", ".
            string.Join(", ", RongHoGates.Winning(new RongHoCoup(RongHoCard.OfKind(round.Faces[0]), RongHoCard.OfKind(round.Faces[1])))
                .Select(gate => HistoryWords.RongHoGate((short)gate))),
            0))];
    }

    // Aviator (game.aviator_round: 506): what the player staked, and the rate the bird reached. A voided round has no result to say.
    private static async Task<List<PlayedRound>> AviatorAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT r.id, r.game_id, r.gn, sum(b.stake)::bigint, r.crash_rate
              FROM game.aviator_round AS r
              JOIN game.aviator_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND r.status = 3
             GROUP BY r.id, r.game_id, r.gn, r.crash_rate
             ORDER BY r.id
            """,
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = ids });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        var played = new List<PlayedRound>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var rate = reader.GetInt32(4);
            played.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.AviatorRound, reader.GetInt64(0)),
                HistoryWords.ServiceOf(reader.GetInt16(1)),
                "AV" + Number(reader.GetInt64(2)),
                "Cược " + HistoryWords.Money(reader.GetInt64(3)),
                string.Create(CultureInfo.InvariantCulture, $"x{rate / 100}.{rate % 100:00}"),
                0));
        }

        return played;
    }

    // Sun Rồng (game.sunrong_round: 501): the colours bet, and the colour the wheel stopped on. A voided round has no result to say.
    private static async Task<List<PlayedRound>> SunRongAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.gn, 0::smallint, ARRAY[r.gem]::smallint[], b.gate, sum(b.amount)::bigint
              FROM game.sunrong_round AS r
              JOIN game.sunrong_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND r.status = 3
             GROUP BY r.id, r.game_id, r.gn, r.gem, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round => new PlayedRound(
            new RoundRef(LedgerReferenceKind.SunRongRound, round.Id),
            HistoryWords.ServiceOf(round.Game),
            "SR" + Number(round.Number),
            Played(round, HistoryWords.SunRongGem),
            HistoryWords.SunRongGem(round.Faces[0]),
            0))];
    }

    // Kỳ Lân (game.qilin_round: 508): the gates bet, and where the qilin stopped - its tile's colour and parity, and a triple, which paid
    // the winning gates x1.5. Faces holds the stop, then the three dice. A voided round has no result to say.
    private static async Task<List<PlayedRound>> QilinAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.gn, 0::smallint, ARRAY[r.end_position, r.d1, r.d2, r.d3]::smallint[], b.gate, sum(b.amount)::bigint
              FROM game.qilin_round AS r
              JOIN game.qilin_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND r.status = 3
             GROUP BY r.id, r.game_id, r.gn, r.end_position, r.d1, r.d2, r.d3, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round => new PlayedRound(
            new RoundRef(LedgerReferenceKind.QilinRound, round.Id),
            HistoryWords.ServiceOf(round.Game),
            "KL" + Number(round.Number),
            Played(round, HistoryWords.QilinGate),
            HistoryWords.QilinStop(round.Faces[0], new QilinDice(round.Faces[1], round.Faces[2], round.Faces[3]).IsTriple),
            0))];
    }

    // Baccarat (game.baccarat_round: Kim Tài 420): the gates bet, and the gates the coup won. Faces holds the Player's cards,
    // then the Banker's, after how many the Player has.
    private static async Task<List<PlayedRound>> BaccaratAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.gn, cardinality(r.player_cards)::smallint, r.player_cards || r.banker_cards, b.gate, sum(b.amount)::bigint
              FROM game.baccarat_round AS r
              JOIN game.baccarat_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND r.status = 3
             GROUP BY r.id, r.game_id, r.gn, r.player_cards, r.banker_cards, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round =>
        {
            var cards = round.Faces.Select(code => new BaccaratCard(code)).ToList();
            var coup = new BaccaratCoup(cards[..round.Room], cards[round.Room..]);
            return new PlayedRound(
                new RoundRef(LedgerReferenceKind.BaccaratRound, round.Id),
                HistoryWords.ServiceOf(round.Game),
                "BA" + Number(round.Number),
                Played(round, HistoryWords.BaccaratGate),
                string.Join(", ", BaccaratGates.Winning(BaccaratOutcome.Of(coup)).Select(gate => HistoryWords.BaccaratGate((short)gate))),
                0);
        })];
    }

    // The slots (game.slot_spin): a spin's total bet, and what it showed in the game's words. A big slot's free spin bet nothing of
    // the player's; its bonus round and the free spins it won are said after its lines. A chain that pays twice (Hải Tặc's five Free
    // symbols, docs/THIET-KE-SLOT-LON.md HT16) says ×2 on each of its spins and on the spin that won it.
    private static async Task<List<PlayedRound>> SlotsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var spins = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            """
            SELECT s.id, s.game_id, s.total_bet, s.symbols, cardinality(s.paid_lines), s.jackpot_won > 0,
                   s.free_spin, s.bonus_multiplier IS NOT NULL, s.free_spins_won, s.multiplier, s.stake, s.lines
              FROM game.slot_spin AS s
             WHERE s.id = ANY($1) AND s.player_id = $2
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var game = reader.GetInt16(1);
            var symbols = reader.GetFieldValue<short[]>(3);
            var free = reader.GetBoolean(6);
            var awarded = reader.GetInt16(8);
            spins.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.SlotSpin, reader.GetInt64(0)),
                HistoryWords.ServiceOf(game),
                HistoryWords.SlotCodeOf(game) + Number(reader.GetInt64(0)),
                free ? "Quay miễn phí" + HistoryWords.Times(reader.GetInt16(9)) : "Cược " + HistoryWords.Money(reader.GetInt64(2)),
                HistoryWords.SlotResult(game, symbols, reader.GetInt32(4), reader.GetBoolean(5))
                    + HistoryWords.SlotExtras(
                        reader.GetBoolean(7),
                        awarded,
                        awarded > 0 ? HistoryWords.ChainMultiplier(game, symbols, reader.GetInt64(10), reader.GetFieldValue<short[]>(11), free) : 1),
                0));
        }

        return spins;
    }

    // The big slots' X2 (game.slot_gamble): a gamble that ended, told under its spin's code so the two lines read together - the
    // win it gambled and how many picks it made; what came of it is the line's net. One that plays has no result yet.
    private static async Task<List<PlayedRound>> GamblesAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var gambles = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            """
            SELECT g.id, g.game_id, g.spin_id, g.base, g.step
              FROM game.slot_gamble AS g
             WHERE g.id = ANY($1) AND g.player_id = $2 AND g.status <> 2
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var game = reader.GetInt16(1);
            gambles.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.SlotGamble, reader.GetInt64(0)),
                HistoryWords.ServiceOf(game),
                HistoryWords.SlotCodeOf(game) + Number(reader.GetInt64(2)) + " X2",
                "Gấp đôi " + HistoryWords.Money(reader.GetInt64(3)),
                Number(reader.GetInt16(4)) + " lần lật",
                0));
        }

        return gambles;
    }

    // Trên Dưới (game.trenduoi_session: 206): ended sessions; an open one has no result yet.
    private static async Task<List<PlayedRound>> TrenDuoiAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rounds = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            """
            SELECT s.id, s.game_id, s.stake, s.step, s.jackpot_won IS NOT NULL
              FROM game.trenduoi_session AS s
             WHERE s.id = ANY($1) AND s.player_id = $2 AND s.status <> 1
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var id = reader.GetInt64(0);
            rounds.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.TrenDuoiSession, id),
                HistoryWords.ServiceOf(reader.GetInt16(1)),
                "TD" + Number(id),
                "Đặt " + HistoryWords.Money(reader.GetInt64(2)),
                Number(reader.GetInt32(3) + 1) + " lần lật" + (reader.GetBoolean(4) ? ", nổ hũ" : ""),
                0));
        }

        return rounds;
    }

    // The cc30 slot family (game.cc30_slot_session): one line a finished session (docs/THIET-KE-SLOT-CC30.md Q13) - its bet, and what it
    // opened in the version's words, read off its steps: the pick, the free option chosen, the free spins played, the pools that popped.
    // An open one has no result yet.
    private static async Task<List<PlayedRound>> Cc30SlotsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var sessions = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            """
            SELECT s.id, s.game_id, s.total_bet,
                   bool_or(t.command = 4),
                   coalesce(max(t.argument) FILTER (WHERE t.command = 2), 0),
                   coalesce(array_agg(t.jackpot_tier ORDER BY t.version) FILTER (WHERE t.jackpot_tier IS NOT NULL), '{}'),
                   bool_or(t.command = 3),
                   count(*) FILTER (WHERE t.command = 5)::int,
                   count(*) FILTER (WHERE t.command = 3)::int,
                   s.extra_level
              FROM game.cc30_slot_session AS s
              JOIN game.cc30_slot_step AS t ON t.session_id = s.id
             WHERE s.id = ANY($1) AND s.player_id = $2 AND s.status = 2
             GROUP BY s.id
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var id = reader.GetInt64(0);
            var game = reader.GetInt16(1);
            sessions.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.Cc30SlotSession, id),
                HistoryWords.ServiceOf(game),
                HistoryWords.Cc30CodeOf(game) + Number(id),
                "Cược " + HistoryWords.Money(reader.GetInt64(2)),
                HistoryWords.Cc30Result(game, reader.GetBoolean(3), reader.GetInt32(4), reader.GetBoolean(6), reader.GetFieldValue<short[]>(5), reader.GetInt32(7), reader.GetInt32(8), reader.GetInt16(9)),
                0));
        }

        return sessions;
    }

    // Bắn Cá (game.banca_session: 400): one line a closed session (docs/THIET-KE-BAN-CA.md §13, code CA - BC is Bầu Cua's) - the
    // bullets that counted and what they staked, refunded bullets left out; its net is the ledger's, as every line's. An open one
    // has no result yet.
    private static async Task<List<PlayedRound>> BanCaAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var sessions = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            """
            SELECT s.id, s.game_id, s.staked - s.refunded,
                   (SELECT coalesce(sum(b.shots - b.refunds), 0)::bigint FROM game.banca_batch AS b WHERE b.session_id = s.id)
              FROM game.banca_session AS s
             WHERE s.id = ANY($1) AND s.player_id = $2 AND s.status = 2
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var id = reader.GetInt64(0);
            sessions.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.BanCaSession, id),
                HistoryWords.ServiceOf(reader.GetInt16(1)),
                "CA" + Number(id),
                "Bắn " + HistoryWords.Money(reader.GetInt64(3)) + " phát, Đặt " + HistoryWords.Money(reader.GetInt64(2)),
                null,
                0));
        }

        return sessions;
    }

    // Blackjack (game.blackjack_round): what the player put in over the round, and the dealer's final count; a voided round shows as none.
    private static async Task<List<PlayedRound>> BlackjackAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rounds = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.gn, p.stake, r.dealer_cards
              FROM game.blackjack_round AS r
              JOIN game.blackjack_round_player AS p ON p.round_id = r.id AND p.player_id = $2
             WHERE r.id = ANY($1) AND r.status = 6
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var points = global::Games.Blackjack.Hand.Points(reader.GetFieldValue<short[]>(4).Select(code => new global::Games.Blackjack.Card(code)));
            rounds.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.BlackjackRound, reader.GetInt64(0)),
                HistoryWords.ServiceOf(reader.GetInt16(1)),
                "BJ" + Number(reader.GetInt64(2)),
                "Cược " + HistoryWords.Money(reader.GetInt64(3)),
                "Nhà cái " + points.ToString(CultureInfo.InvariantCulture) + " điểm",
                0));
        }

        return rounds;
    }

    // Roulette (game.roulette_round: 3D 427): the gates the player still held at the close, and where the ball landed. A round
    // whose every bet was cancelled has no bet left to show, and no line: it netted to nothing.
    private static async Task<List<PlayedRound>> RouletteAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.gn, 0::smallint, ARRAY[r.result], b.gate, sum(b.amount)::bigint
              FROM game.roulette_round AS r
              JOIN game.roulette_bet AS b ON b.round_id = r.id AND b.player_id = $2 AND b.cancelled_by IS NULL
             WHERE r.id = ANY($1) AND r.status = 3
             GROUP BY r.id, r.game_id, r.gn, r.result, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round => new PlayedRound(
            new RoundRef(LedgerReferenceKind.RouletteRound, round.Id),
            HistoryWords.ServiceOf(round.Game),
            "RL" + Number(round.Number),
            Played(round, HistoryWords.RouletteGate),
            Number(round.Faces[0]),
            0))];
    }

    // Xèng (game.xeng_round: Xèng Tài Xỉu 404): the gates bet, and the round's result — where the light stopped (LUCKY with what it
    // picked) and the score. Faces holds the score, then the cells.
    private static async Task<List<PlayedRound>> XengAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.gn, 0::smallint, ARRAY[r.score] || r.cells, b.gate, sum(b.amount)::bigint
              FROM game.xeng_round AS r
              JOIN game.xeng_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND r.status = 3
             GROUP BY r.id, r.game_id, r.gn, r.score, r.cells, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round => new PlayedRound(
            new RoundRef(LedgerReferenceKind.XengRound, round.Id),
            HistoryWords.ServiceOf(round.Game),
            "XG" + Number(round.Number),
            Played(round, HistoryWords.XengGate),
            HistoryWords.XengResult(round.Faces[0], round.Faces[1..]),
            0))];
    }

    // Keno (game.keno_round: 415): the side gates the player backed and how many tickets they bought, and the ten balls — rising, with
    // their total, as the table shows a past result. A refunded round has no balls, and no line: it netted to nothing.
    private static async Task<List<PlayedRound>> KenoAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rounds = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.gn, r.balls, coalesce(g.gates, '{}'), coalesce(g.amounts, '{}'), t.tickets, coalesce(t.amount, 0)
              FROM game.keno_round AS r
              JOIN game.keno_round_player AS p ON p.round_id = r.id AND p.player_id = $2
              LEFT JOIN LATERAL (SELECT array_agg(x.gate ORDER BY x.gate) AS gates, array_agg(x.amount ORDER BY x.gate) AS amounts
                                   FROM (SELECT b.gate, sum(b.amount)::bigint AS amount
                                           FROM game.keno_bet AS b
                                          WHERE b.round_id = r.id AND b.player_id = $2
                                          GROUP BY b.gate) AS x) AS g ON true
             CROSS JOIN LATERAL (SELECT count(*)::integer AS tickets, sum(k.amount)::bigint AS amount
                                   FROM game.keno_ticket AS k
                                  WHERE k.round_id = r.id AND k.player_id = $2) AS t
             WHERE r.id = ANY($1) AND r.status = 3
             ORDER BY r.id
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var gates = reader.GetFieldValue<short[]>(4);
            var amounts = reader.GetFieldValue<long[]>(5);
            var parts = gates.Select((gate, i) => HistoryWords.KenoGate(gate) + "(" + HistoryWords.Money(amounts[i]) + ")").ToList();
            if (reader.GetInt32(6) is var tickets and > 0)
            {
                parts.Add(Number(tickets) + " vé(" + HistoryWords.Money(reader.GetInt64(7)) + ")");
            }

            var balls = reader.GetFieldValue<short[]>(3).Order().ToArray();
            rounds.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.KenoRound, reader.GetInt64(0)),
                HistoryWords.ServiceOf(reader.GetInt16(1)),
                "KN" + Number(reader.GetInt64(2)),
                "Đặt " + string.Join(", ", parts),
                "Tổng " + Number(balls.Sum(ball => (long)ball)) + " (" + string.Join(" ", balls.Select(ball => Number(ball))) + ")",
                0));
        }

        return rounds;
    }

    // The live games (game.live_bet_round: 305, 306, 320-324, 327, 329 — one money layer, docs/THIET-KE-LIVE.md §5.11): the gates the
    // player bet, summed per gate, and the Dealer's result, in the words of the game's own rules (ILiveRules.GateWords, ResultWords).
    // The number is the Dealer's round, as the table shows it. Only a settled round: a refund nets to nothing.
    private static async Task<List<PlayedRound>> LiveAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, ILiveRulesCatalog liveRules, CancellationToken cancellationToken)
    {
        var rows = new List<(long Id, short Game, long Session, string Result, List<(short Gate, long Amount)> Bets)>();
        await using (var command = Command(
                         connection,
                         transaction,
                         """
                         SELECT r.id, r.game_id, r.session_id, r.result_raw, b.gate, sum(b.amount)::bigint
                           FROM game.live_bet_round AS r
                           JOIN game.live_bet AS b ON b.round_id = r.id AND b.player_id = $2
                          WHERE r.id = ANY($1) AND r.status = 3
                          GROUP BY r.id, r.game_id, r.session_id, r.result_raw, b.gate
                          ORDER BY r.id, b.gate
                         """,
                         ids,
                         playerId))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetInt64(0);
                if (rows.Count == 0 || rows[^1].Id != id)
                {
                    rows.Add((id, reader.GetInt16(1), reader.GetInt64(2), reader.GetString(3), []));
                }

                rows[^1].Bets.Add((reader.GetInt16(4), reader.GetInt64(5)));
            }
        }

        return [.. rows.Select(round =>
        {
            // A settled round's game has its rules (its driver could not have opened it without them); should a lane take them
            // back, the line still says what was bet and what came.
            var rules = liveRules.RulesOf(round.Game);
            return new PlayedRound(
                new RoundRef(LedgerReferenceKind.LiveRound, round.Id),
                HistoryWords.ServiceOf(round.Game),
                HistoryWords.LiveCodeOf(round.Game) + Number(round.Session),
                "Đặt " + string.Join(", ", round.Bets.Select(bet =>
                    (rules?.GateWords(bet.Gate) ?? "Cửa " + Number(bet.Gate)) + "(" + HistoryWords.Money(bet.Amount) + ")")),
                rules?.ResultWords(round.Result) ?? round.Result,
                0);
        })];
    }

    // Xì Dách (game.xidach_round: Hoàng Gia 422): the gates the player bet, summed over its hands, and the dealer's hand in the game's
    // words. Only a settled round: a refund nets to nothing, and a round nobody staked on has no bet of the player's.
    private static async Task<List<PlayedRound>> XiDachAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.gn, 0::smallint, r.dealer_cards, b.gate, sum(b.amount)::bigint
              FROM game.xidach_round AS r
              JOIN game.xidach_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND r.status = 4
             GROUP BY r.id, r.game_id, r.gn, r.dealer_cards, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round => new PlayedRound(
            new RoundRef(LedgerReferenceKind.XiDachRound, round.Id),
            HistoryWords.ServiceOf(round.Game),
            "XH" + Number(round.Number),
            Played(round, HistoryWords.XiDachGate),
            "Nhà cái " + HistoryWords.XiDachHand(round.Faces),
            0))];
    }

    // Chắn (game.chan_round): settled rounds the player was dealt in — its table's stake, and how the round ended for it: its win (Ù), a
    // draw ("Hoà Cả Làng", the client's words, ShowResultState7992.ts), or another seat's win. A void gives every hold back: no line.
    private static async Task<List<PlayedRound>> ChanAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rounds = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.gn, r.stake, r.winner, s.place
              FROM game.chan_round AS r
              JOIN game.chan_round_seat AS s ON s.round_id = r.id AND s.player_id = $2
             WHERE r.id = ANY($1) AND r.status = 2
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var winner = reader.IsDBNull(4) ? (short?)null : reader.GetInt16(4);
            rounds.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.ChanRound, reader.GetInt64(0)),
                HistoryWords.ServiceOf(reader.GetInt16(1)),
                "CN" + Number(reader.GetInt64(2)),
                "Cược bàn " + HistoryWords.Money(reader.GetInt64(3)),
                winner is null ? "Hoà Cả Làng" : winner == reader.GetInt16(5) ? "Ù" : "Nhà khác ù",
                0));
        }

        return rounds;
    }

    // Cờ Úp (game.coup_round: gid 402): the stake and the clock, then how it ended for the player — "#CU12 - Cờ Úp bàn 10,000 (5 phút),
    // Thắng: Chiếu bí". Only a settled round: a void moved nothing back and forth. The money is the round's ledger net, as for every game.
    private static async Task<List<PlayedRound>> CoUpAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var played = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.gn, r.stake, r.bank_ms, (r.red_player = $2)::boolean, r.winner, r.reason
              FROM game.coup_round AS r
             WHERE r.id = ANY($1) AND r.status = 3 AND (r.red_player = $2 OR r.black_player = $2)
             ORDER BY r.id
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var side = reader.GetBoolean(5) ? 1 : 2;
            var outcome = reader.IsDBNull(6) ? "Hoà" : reader.GetInt16(6) == side ? "Thắng" : "Thua";
            played.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.CoUpRound, reader.GetInt64(0)),
                HistoryWords.ServiceOf(reader.GetInt16(1)),
                "CU" + Number(reader.GetInt64(2)),
                "Cờ Úp bàn " + HistoryWords.Money(reader.GetInt64(3)) + (reader.GetInt64(4) >= 600_000 ? " (10 phút)" : " (5 phút)"),
                outcome + ": " + HistoryWords.CoUpReason(reader.GetInt16(7)),
                0));
        }

        return played;
    }

    // A pop of a game's jackpot the player shared as a real player (docs/THIET-KE-HU.md §6): a line of its own, with its
    // round's code and the gate it popped on — "#RH12345 - Nổ hũ Hổ, Thắng 5,000,000"; the money is the pop's transfer.
    private static async Task<List<PlayedRound>> JackpotPopsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var pops = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            """
            SELECT p.id, p.game_id, p.gn, p.gate
              FROM game.jackpot_pop AS p
              JOIN game.jackpot_share AS s ON s.pop_id = p.id AND s.player_id = $2 AND s.wallet
             WHERE p.id = ANY($1) AND p.status = 2
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var game = reader.GetInt16(1);
            pops.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.JackpotPop, reader.GetInt64(0)),
                HistoryWords.ServiceOf(game),
                HistoryWords.RoundCode(game) + Number(reader.GetInt64(2)),
                "Nổ hũ " + HistoryWords.JackpotGate(game, reader.GetInt16(3)),
                null,
                0));
        }

        return pops;
    }

    // The card tables (game.card_round): settled rounds the player sat in; the client names no result, only the amounts.
    private static async Task<List<PlayedRound>> CardTablesAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var rounds = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            """
            SELECT r.id, r.game_id, r.stake
              FROM game.card_round AS r
              JOIN game.card_round_seat AS s ON s.round_id = r.id AND s.player_id = $2
             WHERE r.id = ANY($1) AND r.status = 2
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var game = reader.GetInt16(1);
            rounds.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.TableRound, reader.GetInt64(0)),
                HistoryWords.ServiceOf(game),
                HistoryWords.CardCodeOf(game) + Number(reader.GetInt64(0)),
                "Cược bàn " + HistoryWords.Money(reader.GetInt64(2)),
                null,
                0));
        }

        return rounds;
    }

    /// <summary>One round of a gated game with what the player put on each gate.</summary>
    private sealed record GatedRound(long Id, short Game, long Number, short Room, short[] Faces, List<(short Gate, long Amount)> Bets);

    private static async Task<List<GatedRound>> GatedRowsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, long[] ids, long playerId, CancellationToken cancellationToken)
    {
        var rounds = new List<GatedRound>();
        await using var command = Command(connection, transaction, sql, ids, playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var id = reader.GetInt64(0);
            if (rounds.Count == 0 || rounds[^1].Id != id)
            {
                rounds.Add(new GatedRound(id, reader.GetInt16(1), reader.GetInt64(2), reader.GetInt16(3), reader.GetFieldValue<short[]>(4), []));
            }

            rounds[^1].Bets.Add((reader.GetInt16(5), reader.GetInt64(6)));
        }

        return rounds;
    }

    private static string Played(GatedRound round, Func<short, string> door) =>
        "Đặt " + string.Join(", ", round.Bets.Select(bet => door(bet.Gate) + "(" + HistoryWords.Money(bet.Amount) + ")"));

    private static NpgsqlCommand Command(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, long[] ids, long playerId)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = ids });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        return command;
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>The history's words: the games' own (docs/HOP-DONG-TAI-KHOAN-SANH.md §2, each with its client file:line).</summary>
internal static class HistoryWords
{
    /// <summary>An amount as the client's StringUtils.formatNumber writes it: thousands separated by commas.</summary>
    public static string Money(long amount) => amount.ToString("#,0", CultureInfo.InvariantCulture);

    /// <summary>How a Cờ Úp round ended (Games.CoUp.EndReason, V330's game.coup_round.reason), in the client's own words (Config7993 REASON).</summary>
    public static string CoUpReason(short reason) => reason switch
    {
        1 => "Chiếu bí",
        2 => "Ép bí",
        3 => "Xin thua",
        4 => "Hết giờ",
        5 => "Thoát bàn",
        6 => "Cầu hoà",
        7 => "60 nước",
        _ => "Lý do khác",
    };


    /// <summary>
    /// The "Dịch Vụ" of a game: the client's names (InvitePopup.ts:68-82) for 12, 14, 9 and 1; the client has none in words
    /// for Tài Xỉu, Sicbo and Bầu Cua 16 ("Lộc Thú" is the project's).
    /// </summary>
    public static string ServiceOf(long gameId) => gameId switch
    {
        100 => "Tài Xỉu",
        407 => "Sicbo",
        16 => "Bầu Cua Lộc Thú",
        12 => "Bầu Cua",
        14 => "Xóc Đĩa Tứ Linh",
        507 => "Rồng Hổ",
        506 => "Sun Phụng",
        501 => "Sun Rồng",   // the lobby's own name for the game (deploy/client/available-games.json, gameDisplayName)
        508 => "Sun Lân",   // the game's own name in its rules picture (qilin_game/sprites/huongdan.png); none in the client's text
        420 => "Baccarat",
        206 => "Trên Dưới",
        427 => "Roulette",
        13 => "Blackjack",
        404 => "Xèng",      // the lobby's name for the game (available-games.json:64, ico_xeng)
        415 => "Keno",
        422 => "Xì Dách Hoàng Gia",  // the client's own name for the game (Config3966.ts:299, USER_BLOCKED)
        408 => "Chắn",      // the lobby's name for the game (available-games.json:68, ico_chan)
        402 => "Cờ Úp",     // the lobby's name for the game (ico_coup; the rules images)
        // Keno's two jackpots pop under their pool's id, gid × 10 + tier (V243): game.jackpot_pop.game_id is 4156 or 4158.
        4156 or 4158 => "Keno",
        9 => "Xóc Đĩa",
        1 => "Tiến Lên MN",
        2 => "Sâm Lốc",     // the client's own names for the games (textclient.ts:311, sam_name; :271, binh_name; :266, lieng_name)
        4 => "Mậu Binh",
        5 => "Liêng",
        6 => "Poker",       // the client's own name for the game (AloneInvitePopup.ts:132, InvitePopup.ts:91)
        7 => "Xì Tố",       // the client's own name for the game (textclient.ts:243, xito_name)
        8 => "Phỏm",
        199 => "Mini Poker",  // the mini slots' help images name them; the client has no such words in text
        202 => "Kim Cương",
        219 => "Dragon Ball",
        204 => "Thần Tài",  // the project's name for the big slot; the client has none in text either
        205 => "Thủy Cung",  // the same: its bundle is slot_thuycung
        218 => "Avenger",    // the same: its bundle is slot_avenger (AV13)
        217 => "Hải Tặc",    // the same: its bundle is slot_haitac (HT16)
        421 => "Na Tra",    // the project's: the client names it only in its assets (cc30-natra-9929, ico_natra)
        418 => "Ông Đồ",    // the same: cc30-ongdo-9932, ico_ongdo
        429 => "Bí Ngô Ma Quái",    // the same: cc30-haunted-pumpkins-9801, ico_bingomaquai (deploy/client/available-games.json:49)
        411 => "Tứ Thần Thú",    // the same: cc30-tuthanthu-9948, ico_tuthantu (deploy/client/available-games.json:44)
        330 => "Lân Sinh Phú Quý",    // its rule image names it (9738_View_Info_5.jpg: "Lân Sinh Phú Quý có 1024 cách thắng")
        433 => "Frankenstein",    // the same: cc30-frankenstein-9765, ico_frankenstein (deploy/client/available-games.json:46)
        412 => "Tây Du",    // the project's: the client names it only in its assets (cc30-tayduthankhi2-9947, ico_taydu)
        431 => "Santa Hậu Đậu",    // the project's: cc30-the-xmas-bag-9780, ico_santa_haudau (deploy/client/available-games.json:47)
        432 => "Momotaro",    // the same: cc30-momotaro-9812, ico_momotaro (deploy/client/available-games.json:48)
        333 => "Lộc Mã Như Ý",    // its rule image names it (9756 Info_7: "LỘC MÃ NHƯ Ý có tổng cộng 20 dòng"); LOCMANHUY, ico_locmanhuy
        400 => "Bắn Cá",    // the project's: the lobby names it only by its icon (deploy/client/available-games.json:4, ico_banca)
        // The live games (docs/THIET-KE-LIVE.md §5.11): the owner's names of 2026-11-12 — "Live" for every livestream table, and
        // the C5 Xóc Đĩa (321) "Techplay", not to read as 306. The lobby's own name for 306 is "Xóc Dĩa Livestream"
        // (available-games.json:20, gameDisplayName); the history says the owner's.
        305 => "Tài Xỉu Live",
        306 => "Xóc Đĩa Live",
        320 => "Rồng Hổ Live",
        321 => "Xóc Đĩa Techplay",
        322 => "Sicbo Live",
        323 => "Bầu Cua Live",
        324 => "Baccarat Live",
        327 => "Tài Xỉu Jackpot",
        328 => "Baccarat Long Bảo",
        329 => "Xóc Đĩa Jackpot",
        313 => "Volta",
        325 => "Volta S",
        435 => "Roulette Live",   // the C5 Roulette table; its rules picture says "ROULETTE" (sprites/BigAtlas/Tut.png), 427 is "Roulette"
        _ => "Game bài",
    };

    /// <summary>The two letters of a live game's round code (docs/THIET-KE-LIVE.md §5.11: the history's own, one per game).</summary>
    public static string LiveCodeOf(long gameId) => gameId switch
    {
        305 => "LT",
        306 => "LX",
        320 => "LR",
        321 => "LD",
        322 => "LC",
        323 => "LB",
        324 => "LA",
        327 => "LK",
        328 => "LG",
        329 => "LJ",
        313 => "VT",
        325 => "VS",
        435 => "LO",
        _ => "LV",
    };

    /// <summary>The two letters of a card game's round code (the history's own; the client shows no round number there).</summary>
    public static string CardCodeOf(long gameId) => gameId == 1 ? "TL" : "GB";

    /// <summary>The two letters of a slot's spin code (the history's own, one for each version of the family).</summary>
    public static string SlotCodeOf(long gameId) => gameId switch
    {
        199 => "MP",
        202 => "KC",
        204 => "TT",
        205 => "TC",
        218 => "AG",
        217 => "HT",
        _ => "DB",
    };

    /// <summary>The two letters of a cc30 slot's session code (Q13: the history's own, one for each version of the family).</summary>
    public static string Cc30CodeOf(long gameId) => gameId switch
    {
        421 => "NT",
        418 => "OD",
        429 => "BN",
        411 => "TU",
        330 => "LS",
        433 => "FK",
        412 => "TY",    // TD is Trên Dưới's (206)
        431 => "SA",
        432 => "MM",
        333 => "LM",
        _ => throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not a cc30 slot."),
    };

    /// <summary>
    /// What a cc30 slot session opened, in its version's words (IMG 3-8 of Na Tra: Thiên Kiếp, Đại Chiến, Luyện Công, the four fires;
    /// IMG 2-3 of Ông Đồ: its free game, Hũ Tài and Hũ Lộc), or null for a session that opened nothing and popped nothing: its bet and
    /// its net say it all.
    /// </summary>
    /// <param name="picked">A pick was played (mg): Na Tra's Thiên Kiếp.</param>
    /// <param name="option">The free option chosen (fo), 0 for none.</param>
    /// <param name="freeSpins">A free spin was played (fg).</param>
    /// <param name="tiers">The pools it popped, in the order they popped (JackpotTier: 1 Mini ... 4 Grand).</param>
    /// <param name="respins">The respins played (rg): Bí Ngô's, Frankenstein's, Momotaro's dogs.</param>
    /// <param name="freeSteps">The free spins played (fg): Tứ Thần Thú's tumbles and guardians, one fg each.</param>
    /// <param name="extraLevel">The session's extra level: Santa's bought free game is 1.</param>
    public static string? Cc30Result(short gameId, bool picked, int option, bool freeSpins, short[] tiers, int respins = 0, int freeSteps = 0, int extraLevel = 0) => gameId switch
    {
        421 => NaTraResult(picked, option, tiers),
        418 => OngDoResult(freeSpins, tiers),
        429 => BiNgoResult(respins, freeSpins, tiers),
        411 => TuThanThuResult(freeSteps, tiers),
        330 => LanSinhResult(picked, freeSpins, tiers),
        // Frankenstein's respins of its free game, the free game and its one GRAND (GameConfig97652.ts:29-41) are told in the same words.
        433 => BiNgoResult(respins, freeSpins, tiers),
        412 => TayDuResult(picked, freeSpins, tiers),
        431 => SantaResult(extraLevel == 1, freeSpins, tiers),
        // Momotaro's dogs' respins, the free game against the Oni King and its one GRAND (JP_NAMES ["GRAND"], Config9812.ts:25): the same words.
        432 => BiNgoResult(respins, freeSpins, tiers),
        333 => LocMaNhuYResult(freeSpins, tiers),
        _ => throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not a cc30 slot."),
    };

    // Lộc Mã Như Ý's free game and its one GRAND, which its rules call "Mã Đáo Thành Công" (9756 Info_4). Its walking Horses, the Drum and
    // the Firework are the spins' own: the line does not tell them.
    private static string? LocMaNhuYResult(bool freeSpins, short[] tiers)
    {
        var said = new List<string>();
        if (freeSpins)
        {
            said.Add("Vòng miễn phí");
        }

        if (tiers.Length > 0)
        {
            said.Add("Mã Đáo Thành Công - nổ hũ GRAND");
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Santa's free game "Đêm Giáng Sinh" — bought ("Mua 3 Scatter", Config9780.ts:265-267) or opened by three Scatters — and its one jackpot
    // (JP_NAMES ["GRAND"], Config9780.ts:24). Its tumbles, each a step, are the spin's own: the line does not count them.
    private static string? SantaResult(bool bought, bool freeSpins, short[] tiers)
    {
        var said = new List<string>();
        if (bought)
        {
            said.Add("Mua vòng miễn phí");
        }
        else if (freeSpins)
        {
            said.Add("Vòng miễn phí");
        }

        if (tiers.Length > 0)
        {
            said.Add("nổ hũ GRAND");
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Tứ Thần Thú's chain — its tumbles and its guardians, each a step — and its one jackpot (JP_NAMES ["GRAND"], Config9948.ts:25).
    private static string? TuThanThuResult(int freeSteps, short[] tiers)
    {
        var said = new List<string>();
        if (freeSteps > 0)
        {
            said.Add("Rơi tầng " + freeSteps.ToString(CultureInfo.InvariantCulture) + " bước");
        }

        if (tiers.Length > 0)
        {
            said.Add("nổ hũ GRAND");
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Lân Sinh's free game and Lì Xì Phát Lộc with the jackpot it won, by the names its rules give them (JP_NAMES, Config9738.ts:25; LSIMG 2).
    private static string? LanSinhResult(bool picked, bool freeSpins, short[] tiers)
    {
        var said = new List<string>();
        if (freeSpins)
        {
            said.Add("Vòng miễn phí");
        }

        if (picked)
        {
            said.Add("Lì Xì Phát Lộc" + (tiers.Length == 0 ? "" : " nổ hũ " + string.Join(", ", tiers.Select(tier => tier switch
            {
                1 => "MINI",
                2 => "MINOR",
                3 => "MAJOR",
                4 => "GRAND",
                _ => throw new ArgumentOutOfRangeException(nameof(tiers), tier, "Not a jackpot tier."),
            }))));
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Tây Du's Tiệc Bàn Đào with the jackpot it won and its Đại Náo Thiên Cung, in the order the session plays them (TDIMG 5, 6; JP_NAMES
    // GRAND, MAJOR, MINOR, Config9947.ts:27).
    private static string? TayDuResult(bool picked, bool freeSpins, short[] tiers)
    {
        var said = new List<string>();
        if (picked)
        {
            said.Add("Tiệc Bàn Đào" + (tiers.Length == 0 ? "" : " nổ hũ " + string.Join(", ", tiers.Select(tier => tier switch
            {
                2 => "MINOR",
                3 => "MAJOR",
                4 => "GRAND",
                _ => throw new ArgumentOutOfRangeException(nameof(tiers), tier, "Not a jackpot tier of Tây Du."),
            }))));
        }

        if (freeSpins)
        {
            said.Add("Đại Náo Thiên Cung");
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Bí Ngô's respins, its free game and its one jackpot by the name its rules give it (JP_NAMES ["GRAND"], Config9801.ts:25).
    private static string? BiNgoResult(int respins, bool freeSpins, short[] tiers)
    {
        var said = new List<string>();
        if (respins > 0)
        {
            said.Add(respins.ToString(CultureInfo.InvariantCulture) + " lượt respin");
        }

        if (freeSpins)
        {
            said.Add("Vòng miễn phí");
        }

        if (tiers.Length > 0)
        {
            said.Add("nổ hũ GRAND");
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Ông Đồ's free game, and its two jackpots by the names its rules give them (JP_NAMES, Config9932.ts:26; IMG 3).
    private static string? OngDoResult(bool freeSpins, short[] tiers)
    {
        var said = new List<string>();
        if (freeSpins)
        {
            said.Add("Vòng miễn phí");
        }

        if (tiers.Length > 0)
        {
            said.Add("nổ " + string.Join(", ", tiers.Select(tier => tier switch
            {
                3 => "Hũ Lộc",
                4 => "Hũ Tài",
                _ => throw new ArgumentOutOfRangeException(nameof(tiers), tier, "Ông Đồ pops Hũ Lộc (MAJOR) and Hũ Tài (GRAND)."),
            })));
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    private static string? NaTraResult(bool picked, int option, short[] tiers)
    {

        var said = new List<string>();
        if (picked)
        {
            said.Add("Thiên Kiếp");
        }

        if (option is 1 or 2)
        {
            said.Add(option == 1 ? "Đại Chiến" : "Luyện Công");
        }

        if (tiers.Length > 0)
        {
            said.Add("nổ hũ " + string.Join(", ", tiers.Select(tier => tier switch
            {
                1 => "Xích Hỏa",
                2 => "Tử Hỏa",
                3 => "Thanh Hỏa",
                4 => "Lam Hỏa",
                _ => throw new ArgumentOutOfRangeException(nameof(tiers), tier, "Not a jackpot tier."),
            })));
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    /// <summary>
    /// What a big slot's spin did beyond its lines, in the history's own words: its bonus round, the free spins it won - "×2" after them
    /// when their chain pays twice (Hải Tặc, HT16).
    /// </summary>
    public static string SlotExtras(bool bonus, short freeSpinsWon, int chainMultiplier = 1) =>
        (bonus ? ", vòng thưởng" : "")
        + (freeSpinsWon > 0 ? ", +" + freeSpinsWon.ToString(CultureInfo.InvariantCulture) + " lượt miễn phí" + Times(chainMultiplier) : "");

    /// <summary>" ×2" for what a chain pays twice; nothing at ×1.</summary>
    public static string Times(int multiplier) => multiplier > 1 ? " ×" + multiplier.ToString(CultureInfo.InvariantCulture) : "";

    /// <summary>
    /// The multiplier of the chain a spin's symbols won, read again by the game's own rules: only the version with a chain of its own
    /// awards one above 1, from a paid spin (a free spin of a chain awards nothing). 1 for a game that is no slot of the family.
    /// </summary>
    public static int ChainMultiplier(short gameId, short[] symbols, long stake, short[] lines, bool free) =>
        SlotMachines.Of(gameId) is { } machine && !(free && machine.Chain is not null)
            ? machine.Evaluate(symbols, stake, [.. lines.Select(line => (int)line)]).FreeSpinMultiplier
            : 1;

    /// <summary>A spin's result: the hand of a version without lines (Mini Poker), else how many lines paid; a pop by its name.</summary>
    public static string SlotResult(short gameId, short[] symbols, int paidLines, bool jackpot)
    {
        var machine = SlotMachines.Of(gameId) ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not a mini slot.");
        return jackpot || machine.Lines.Count == 1 ? machine.Describe(symbols, jackpot) : paidLines + " dòng";
    }

    /// <summary>TaiXiuGameView.ts:70-71: 1 Tài, 2 Xỉu.</summary>
    public static string TaiXiuSide(short side) => side == 1 ? "Tài" : "Xỉu";

    /// <summary>The letters a game's round codes start with, as its family's lines write them: a pop's line uses its round's.</summary>
    public static string RoundCode(short gameId) => gameId switch
    {
        16 or 12 => "BC",
        14 or 9 => "XD",
        507 => "RH",
        427 => "RL",
        506 => "AV",
        501 => "SR",
        508 => "KL",
        4156 or 4158 => "KN",
        _ => throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not a game with a shared jackpot."),
    };

    /// <summary>The gate a game's jackpot popped on, in the words its bets' lines use (docs/THIET-KE-HU.md §13).</summary>
    public static string JackpotGate(short gameId, short gate) => gameId switch
    {
        16 or 12 => BauCuaAnimal(gate),
        14 or 9 => XocDiaDoor(gate),
        507 => RongHoGate(gate),
        427 => "số " + RouletteGate(gate),
        501 => SunRongGem(gate),
        // Kỳ Lân pops on a gate, 0 Chẵn to 6 Lam: the words its bets' lines use.
        508 => QilinGate(gate),
        // Aviator pops on gate 0 alone: every bet of the round (V203, AviatorRoundStore.JackpotGate).
        506 when gate == 0 => "cả ván",
        // Keno pops on its tier: JP6 or JP8, the client's names (V243 writes the tier as the pop's gate).
        4156 when gate == 6 => "JP6",
        4158 when gate == 8 => "JP8",
        _ => throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not a game whose jackpot pops on a gate."),
    };

    /// <summary>
    /// The colours in the words of the client's rules picture (superdragonball/data/sprites/big/hd_sdb.png, "Màu ngọc"): 1 Vàng, 2 Hồng,
    /// 3 Đỏ, 4 Tím, 5 Lam, 6 Lục, 7 Trắng.
    /// </summary>
    public static string SunRongGem(short gem) => gem switch
    {
        1 => "Vàng",
        2 => "Hồng",
        3 => "Đỏ",
        4 => "Tím",
        5 => "Lam",
        6 => "Lục",
        7 => "Trắng",
        _ => throw new ArgumentOutOfRangeException(nameof(gem), gem, "A Sun Rồng colour is 1 to 7."),
    };

    /// <summary>Kỳ Lân's gates in the words of the client's rules picture (qilin_game/sprites/huongdan.png; GameTypes.ts:56-65).</summary>
    public static string QilinGate(short gate) => gate switch
    {
        0 => "Chẵn",
        1 => "Lẻ",
        2 => "Vàng",
        3 => "Hồng",
        4 => "Đỏ",
        5 => "Tím",
        6 => "Lam",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Kỳ Lân gate is 0 to 6."),
    };

    /// <summary>Where the qilin stopped, as its two winning gates: the tile's colour, then its parity; ", bộ ba" when the dice were a triple.</summary>
    public static string QilinStop(short tile, bool triple) =>
        QilinGate((short)QilinBoard.ColourOf(tile)) + ", " + QilinGate((short)QilinBoard.ParityOf(tile)) + (triple ? ", bộ ba" : "");

    /// <summary>
    /// Keno's twenty side gates in the rules image's words (docs/HOP-DONG-KENO.md §8.2; Config3995.ts MAP_BET_BOX 1..20).
    /// </summary>
    public static string KenoGate(short gate) => gate switch
    {
        1 => "Tài",
        2 => "Xỉu",
        3 => "Điểm 205",
        4 => "Rồng",
        5 => "Hổ",
        6 => "Hòa",
        7 => "Trên",
        8 => "Dưới",
        9 => "Giữa",
        10 => "Chẵn",
        11 => "Lẻ",
        12 => "Kim",
        13 => "Mộc",
        14 => "Thủy",
        15 => "Hỏa",
        16 => "Thổ",
        17 => "Lẻ Tài",
        18 => "Chẵn Tài",
        19 => "Lẻ Xỉu",
        20 => "Chẵn Xỉu",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Keno gate is 1 to 20."),
    };

    /// <summary>RHViewController.ts:732-751: 1 Rồng, 2 Hổ, 3 Hòa, 4 Rồng Đen, 5 Hổ Đen, 6 Rồng Đỏ, 7 Hổ Đỏ.</summary>
    public static string RongHoGate(short gate) => gate switch
    {
        1 => "Rồng",
        2 => "Hổ",
        3 => "Hòa",
        4 => "Rồng Đen",
        5 => "Hổ Đen",
        6 => "Rồng Đỏ",
        7 => "Hổ Đỏ",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Rồng Hổ gate is 1 to 7."),
    };

    /// <summary>
    /// Config3971.ts BET_IDS 1..5: Player, Banker, Tie, Player pair, Banker pair — in the words the client's own chat uses for
    /// them (Config3971.ts:77 CHAT_SUGGEST: "Con", "Cái", "Hoà", "Đôi"); the client names no gate in its history popup (it
    /// draws them, PopupHistory3971.ts:407).
    /// </summary>
    public static string BaccaratGate(short gate) => gate switch
    {
        1 => "Con",
        2 => "Cái",
        3 => "Hoà",
        4 => "Con Đôi",
        5 => "Cái Đôi",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Baccarat gate is 1 to 5."),
    };

    /// <summary>
    /// The bet in the words of the rules page (content_helpinfo1.png: "Cược đôi", "Cược hàng", "Cược góc", "Cược 2 hàng";
    /// GameDefine3959.ts RED, BLACK, ODD, EVEN, SMALL, BIG, LINE1..3, GROUP1..3), with the numbers it covers; the client names no
    /// gate in its history popup (it draws them, HistoryItem3959.ts:157-170).
    /// </summary>
    public static string RouletteGate(short gate)
    {
        var info = RouletteGates.Of(gate);
        var numbers = string.Join('-', info.Numbers);
        return info.Group switch
        {
            RouletteGateGroup.Straight => numbers,
            RouletteGateGroup.Split => "Đôi " + numbers,
            RouletteGateGroup.Street => "Hàng " + numbers,
            RouletteGateGroup.Corner => "Góc " + numbers,
            RouletteGateGroup.Line => "2 Hàng " + numbers,
            _ => gate switch
            {
                149 => "Cột 1",
                150 => "Cột 2",
                151 => "Cột 3",
                152 => "Tá 1",
                153 => "Tá 2",
                154 => "Tá 3",
                155 => "Đỏ",
                156 => "Đen",
                157 => "Lẻ",
                158 => "Chẵn",
                159 => "Nhỏ",
                160 => "Lớn",
                _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "An outside bet of Roulette is 149 to 160."),
            },
        };
    }

    /// <summary>
    /// Config3985.ts MAP_BET_BOX 1..10: Tài, Xỉu, then the pictures — in the words of the rules pages (help_info_Xeng_1.png: "cửa Cam
    /// và Táo", "TÀI/XỈU"); the client names no gate in text, it draws them.
    /// </summary>
    public static string XengGate(short gate) => gate switch
    {
        1 => "Tài",
        2 => "Xỉu",
        3 => "Xoài",
        4 => "Dưa hấu",
        5 => "Táo",
        6 => "Cam",
        7 => "Chuông",
        8 => "BAR",
        9 => "Ngôi sao",
        10 => "777",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Xèng gate is 1 to 10."),
    };

    /// <summary>
    /// A Xèng round's result: where the light stopped — the picture (Config3985.ts MAP_RESULT_BOX), or LUCKY with what it picked — and
    /// the score with its side, 7 losing both: "Chuông - 9 Tài", "LUCKY (BAR x100, Cam) - 7 Hoà". Letters, digits and plain
    /// punctuation only, as every other game's line.
    /// </summary>
    public static string XengResult(short score, short[] cells)
    {
        var result = global::Games.Xeng.RoundResult.Of(score, [.. cells.Select(cell => (int)cell)]);
        var light = result.IsLucky
            ? "LUCKY (" + string.Join(", ", result.Picks.Select(cell => XengPicture(global::Games.Xeng.Ring.KindAt(cell)))) + ")"
            : XengPicture(global::Games.Xeng.Ring.KindAt(result.Stop));
        var side = result.Side switch
        {
            global::Games.Xeng.ScoreSide.Big => "Tài",
            global::Games.Xeng.ScoreSide.Small => "Xỉu",
            _ => "Hoà",
        };
        return light + " - " + score.ToString(CultureInfo.InvariantCulture) + " " + side;
    }

    /// <summary>A Xèng picture's name, as the result lines say it (the admin board names the pictures the same way).</summary>
    internal static string XengPicture(global::Games.Xeng.SymbolKind kind) => kind switch
    {
        global::Games.Xeng.SymbolKind.Mango => "Xoài",
        global::Games.Xeng.SymbolKind.MangoX3 => "Xoài x3",
        global::Games.Xeng.SymbolKind.Watermelon => "Dưa hấu",
        global::Games.Xeng.SymbolKind.WatermelonX3 => "Dưa hấu x3",
        global::Games.Xeng.SymbolKind.Apple => "Táo",
        global::Games.Xeng.SymbolKind.AppleX3 => "Táo x3",
        global::Games.Xeng.SymbolKind.Orange => "Cam",
        global::Games.Xeng.SymbolKind.OrangeX3 => "Cam x3",
        global::Games.Xeng.SymbolKind.Bell => "Chuông",
        global::Games.Xeng.SymbolKind.BellX3 => "Chuông x3",
        global::Games.Xeng.SymbolKind.BarX100 => "BAR x100",
        global::Games.Xeng.SymbolKind.BarX50 => "BAR x50",
        global::Games.Xeng.SymbolKind.BarX25 => "BAR x25",
        global::Games.Xeng.SymbolKind.Star => "Ngôi sao",
        global::Games.Xeng.SymbolKind.StarX3 => "Ngôi sao x3",
        global::Games.Xeng.SymbolKind.TripleSeven => "777",
        global::Games.Xeng.SymbolKind.TripleSevenX3 => "777 x3",
        global::Games.Xeng.SymbolKind.Jackpot => "JACKPOT",
        _ => "LUCKY",
    };

    /// <summary>BauCuaController.ts:1710-1726: 0 Nai, 1 Bầu, 2 Gà, 3 Cá, 4 Cua, 5 Tôm.</summary>
    public static string BauCuaAnimal(short face) => face switch
    {
        0 => "Nai",
        1 => "Bầu",
        2 => "Gà",
        3 => "Cá",
        4 => "Cua",
        _ => "Tôm",
    };

    /// <summary>XocDiaFullScreenGameView.ts:723: the seven doors by eid.</summary>
    public static string XocDiaDoor(short gate) => gate switch
    {
        0 => "4 Đỏ",
        1 => "3 Đỏ",
        2 => "Chẵn",
        3 => "3 Trắng",
        4 => "4 Trắng",
        5 => "Lẻ",
        _ => "Sấp Đôi",
    };

    /// <summary>
    /// XocDiaFullScreenGameView.ts:717: "Chẵn" or "Lẻ" by the white coins, then "/4 Đỏ", "/3 Đỏ", "/3 Trắng", "/4 Trắng" — and
    /// "/Sấp Đôi" for two whites only where that door is offered.
    /// </summary>
    public static string XocDiaResult(int whiteCount, bool doublePairOffered) =>
        (whiteCount % 2 == 0 ? "Chẵn" : "Lẻ") + whiteCount switch
        {
            0 => "/4 Đỏ",
            1 => "/3 Đỏ",
            3 => "/3 Trắng",
            4 => "/4 Trắng",
            _ => doublePairOffered ? "/Sấp Đôi" : "",
        };

    /// <summary>
    /// The Sicbo gates in the words of cc-common's BTPopupHistory.ts:411-596 where it has words (Chẵn, Lẻ, Tài, Xỉu, Bão Bất
    /// Kì, Bão(n), NHẤT…LỤC, Tổng(n)); the doubles and pairs it draws as dice: "Đôi(n)", "Cặp(a-b)".
    /// </summary>
    public static string SicboGate(short id)
    {
        var gate = SicboGates.Of(id);
        return gate.Kind switch
        {
            SicboGateKind.Even => "Chẵn",
            SicboGateKind.Odd => "Lẻ",
            SicboGateKind.Tai => "Tài",
            SicboGateKind.Xiu => "Xỉu",
            SicboGateKind.SpecificDouble => "Đôi(" + gate.Face + ")",
            SicboGateKind.AnyTriple => "Bão Bất Kì",
            SicboGateKind.SpecificTriple => "Bão(" + gate.Face + ")",
            SicboGateKind.TwoDiceCombination => "Cặp(" + gate.Face + "-" + gate.OtherFace + ")",
            SicboGateKind.SingleFace => SingleFaces[gate.Face - 1],
            _ => "Tổng(" + gate.Total + ")",
        };
    }

    /// <summary>PopupHistory3979.ts:500-523: "12 / TÀI", "9 / XỈU", "3 / BÃO" (a triple is neither).</summary>
    public static string SicboResult(short[] dice)
    {
        var total = dice.Sum(die => die);
        var side = dice[0] == dice[1] && dice[1] == dice[2] ? "BÃO" : total > 10 ? "TÀI" : "XỈU";
        return total + " / " + side;
    }

    private static readonly string[] SingleFaces = ["NHẤT", "NHỊ", "TAM", "TỨ", "NGŨ", "LỤC"];

    /// <summary>
    /// Xì Dách's gates (V260's game.xidach_bet.gate): the main bet, the dealer's pair, the hand's pair, a cross bet — in the game's own words
    /// ("Không Cược Tụ Chính.", Config3966.ts:298; the board draws the others).
    /// </summary>
    public static string XiDachGate(short gate) => gate switch
    {
        1 => "Tụ Chính",
        2 => "Cái Đôi",
        3 => "Con Đôi",
        4 => "Đánh Biên",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Xì Dách gate is 1 to 4."),
    };

    /// <summary>A Xì Dách hand in the game's words: "Xì Bàng", "Xì Dách", "Ngũ Linh", "Quắc", or its points ("17 điểm").</summary>
    public static string XiDachHand(short[] cards)
    {
        var hand = global::Games.XiDach.Hand.Of([.. cards.Select(card => new global::Games.XiDach.Card(card))]);
        return hand.Kind switch
        {
            global::Games.XiDach.HandKind.DoubleAces => "Xì Bàng",
            global::Games.XiDach.HandKind.Blackjack => "Xì Dách",
            global::Games.XiDach.HandKind.FiveCards => "Ngũ Linh",
            global::Games.XiDach.HandKind.Busted or global::Games.XiDach.HandKind.OverPoint => "Quắc",
            _ => hand.Total.ToString(CultureInfo.InvariantCulture) + " điểm",
        };
    }
}
