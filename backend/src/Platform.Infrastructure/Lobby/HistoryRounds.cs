using System.Globalization;
using System.Text;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.DaoVang;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Plinko;
using Games.Plinko;
using Games.Slots;
using Games.Slots.Aztec;
using Games.Slots.Cc30;
using BaccaratCard = Games.Baccarat.Card;
using BaccaratCoup = Games.Baccarat.Coup;
using BaccaratGates = Games.Baccarat.Gates;
using BaccaratOutcome = Games.Baccarat.OutcomeClass;
using PlinkoPayRates = Games.Plinko.PayRates;
using RongHoCard = Games.RongHo.Card;
using RongHoCoup = Games.RongHo.Coup;
using RongHoGates = Games.RongHo.Gates;
using RongHoKtekGates = Games.RongHo.Ktek.RongHoKtekGates;
using RongHoKtekVariant = Games.RongHo.Ktek.RongHoKtekVariant;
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
/// <param name="Game">The game the round is of (its canonical id): what names it (<see cref="Service"/>) and what the generation-B history
/// tells the client it is.</param>
/// <param name="Code">The round as the line names it: the game's two letters and its round number ("XD4426407").</param>
/// <param name="Number">The round's number alone, as its game shows it — the "#" of its own history (Tài Xỉu's sid, a slot's spin, Lô Đề's
/// draw key): what the generation-B all-games history shows in its session column.</param>
/// <param name="Played">What the player put in: "Đặt Lẻ(100)", or a card table's "Cược bàn 1,000".</param>
/// <param name="Result">The round's result in its game's words; null when the game shows none (a card table).</param>
/// <param name="Net">What the round moved on the player's main account, all of it (the ledger's, filled in by the reader).</param>
internal sealed record PlayedRound(RoundRef Ref, short Game, string Code, string Number, string Played, string? Result, long Net)
{
    /// <summary>The "Dịch Vụ" of the round's game.</summary>
    public string Service => HistoryWords.ServiceOf(Game);

    /// <summary>
    /// A card table's stake (the table's level, "Cược bàn"): what the round's line says the player staked — never the ledger's movements,
    /// which at a card table are a hold (hold model) or nothing at all on the main account (table-stack model). Null for any other game.
    /// </summary>
    public long? TableStake { get; init; }

    /// <summary>
    /// What the player staked in a round whose stake and win are ONE ledger transaction — a slot spin (SlotSpinStore: one Settle) —, read from
    /// its own row: the ledger nets the two on the main account, so a spin that won moves nothing out of it (and one that paid back exactly its
    /// stake moves nothing at all). 0 for a free spin. Null for any other game. Read by the quests (ticket C, C3b) and the all-games history's
    /// "Cược" (C2a; the lead, 2026-12-18).
    /// </summary>
    public long? SpinStake { get; init; }

    /// <summary>
    /// The line of its game the round was played on, where the client names the lines apart: Lô Đề Siêu Tốc MD5's stream, its minutes
    /// ("1", "3", "5": game.lode_draw.stream). Null for any other game.
    /// </summary>
    public string? Line { get; init; }

    /// <summary>
    /// How the round ended: settled (the default), voided — every stake given back, no result (read only when asked,
    /// <see cref="HistoryRounds.ReadAsync"/>'s <c>withVoided</c>) —, or settled with the whole stake given back unmatched (Tài Xỉu's balancing).
    /// </summary>
    public HistoryEnd End { get; init; }

    /// <summary>
    /// What the round tells beyond its words, for the generation-B all-games cells that read it (ticket C, C2b-2): filled in by the readers
    /// that have it in their own row; null for the others.
    /// </summary>
    public RoundDetail? Detail { get; init; }

    /// <summary>
    /// What of the stake came back inside the round, never played: Tài Xỉu's balancing (round_player.refund, paid in the settlement), an
    /// Aviator bet still open when its round was voided while another cashed out. The debits of such a round are everything placed, so what the
    /// player staked is the debits less this, in the history and in the quests' reckoning alike (<see cref="GameHistory.ReadAllGamesAsync"/>,
    /// <see cref="EndedRound.Stake"/>, which keeps the debits in <see cref="EndedRound.Placed"/>);
    /// 0 for every other round, and for a <see cref="HistoryEnd.Voided"/> line, which keeps the stake it was placed with (what the round that
    /// was called off held). A round whose stake came back whole this way is <see cref="HistoryEnd.WhollyRefunded"/> and staked nothing.
    /// </summary>
    public long Refund { get; init; }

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
    // The tables with the seventh gate, "Sấp Đôi": Tứ Linh's (14) Hoa Chu Tước 1 and Hải Huyền Vũ 2 (Hoàng Kim Long 0 and Phong Bạch Hổ 3
    // have six; Xóc Đĩa thường, 9, six). The client names a two-white result "Sấp Đôi" only where the gate is there
    // (XocDiaFullScreenGameView.ts:717; XocDiaTuLinhGameView.ts:886-903).
    private const short TuLinhGame = 14;
    private static readonly HashSet<short> TuLinhRoomsWithDoublePair = [1, 2];

    // game.card_round.money_model (V050): 1 hold-per-round, 2 table stack.
    private const short HoldModel = 1;
    private const short TableStackModel = 2;

    /// <summary>
    /// The rounds of <paramref name="rounds"/> that have ended with a result, with what the player bet in them; no net yet. With
    /// <paramref name="withVoided"/>, the rounds voided and refunded too (<see cref="HistoryEnd.Voided"/>, no result) — the generation-B all-games
    /// history's "Huỷ" (ticket C, C2b) — of the families a generation-B game plays: Tài Xỉu, Bầu Cua, Xóc Đĩa, Sicbo, Baccarat, Aviator, the live games, Xì Dách,
    /// the hold-model card tables, Bát Môn, Tam Hoa, Keno 2415 and Lô Đề. A void that is not over yet (frozen, quarantined) is none; the
    /// Sunwin-era families (Rồng Hổ 507, Roulette 427, Keno 415) never read theirs; a table-stack card round's void
    /// moves no money and has no line to show. Every other reader — the quests, the popup, the server's own reckoning — reads settled rounds alone.
    /// </summary>
    public static async Task<List<PlayedRound>> ReadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long playerId,
        IReadOnlyCollection<RoundRef> rounds,
        ILiveRulesCatalog liveRules,
        bool withVoided,
        CancellationToken cancellationToken)
    {
        var played = new List<PlayedRound>();
        foreach (var family in rounds.GroupBy(round => round.Kind))
        {
            var ids = family.Select(round => round.Id).Distinct().ToArray();
            switch (family.Key)
            {
                case LedgerReferenceKind.GameRound:
                    played.AddRange(await TaiXiuAsync(connection, transaction, playerId, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.SicboRound:
                    played.AddRange(await SicboAsync(connection, transaction, playerId, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.BauCuaRound:
                    played.AddRange(await BauCuaAsync(connection, transaction, playerId, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.XocDiaRound:
                    played.AddRange(await XocDiaAsync(connection, transaction, playerId, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.RongHoRound:
                    played.AddRange(await RongHoAsync(connection, transaction, playerId, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.AviatorRound:
                    played.AddRange(await AviatorAsync(connection, transaction, playerId, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.BaccaratRound:
                    played.AddRange(await BaccaratAsync(connection, transaction, playerId, ids, withVoided, cancellationToken).ConfigureAwait(false));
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
                case LedgerReferenceKind.DaoVangSession:
                    played.AddRange(await DaoVangAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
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
                case LedgerReferenceKind.KenoRound:
                    played.AddRange(await KenoAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.XiDachRound:
                    played.AddRange(await XiDachAsync(connection, transaction, playerId, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.LiveRound:
                    played.AddRange(await LiveAsync(connection, transaction, playerId, ids, liveRules, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.TableRound:
                case LedgerReferenceKind.TableStackRound:
                    played.AddRange(await CardTablesAsync(connection, transaction, playerId, family.Key, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.BatMonRound:
                    played.AddRange(await StakedRoundsAsync(connection, transaction, playerId, family.Key, BatMonRounds, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.TamHoaRound:
                    played.AddRange(await StakedRoundsAsync(connection, transaction, playerId, family.Key, TamHoaRounds, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.HacHongRound:
                    played.AddRange(await StakedRoundsAsync(connection, transaction, playerId, family.Key, HacHongRounds, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.RussianRouletteRound:
                    played.AddRange(await StakedRoundsAsync(
                        connection, transaction, playerId, family.Key, RussianRouletteRounds, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.LongTuRound:
                    played.AddRange(await StakedRoundsAsync(connection, transaction, playerId, family.Key, LongTuRounds, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.KenoTwentyOfEightyRound:
                    played.AddRange(await StakedRoundsAsync(
                        connection, transaction, playerId, family.Key, KenoTwentyOfEightyRounds, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.NumberGameRound:
                    played.AddRange(await NumberGameRoundsAsync(
                        connection, transaction, playerId, family.Key, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.PlinkoSpin:
                    played.AddRange(await PlinkoSpinsAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.LoDeDraw:
                    played.AddRange(await LoDeDrawsAsync(connection, transaction, playerId, ids, withVoided, cancellationToken).ConfigureAwait(false));
                    break;
                case LedgerReferenceKind.JackpotPop:
                    played.AddRange(await JackpotPopsAsync(connection, transaction, playerId, ids, cancellationToken).ConfigureAwait(false));
                    break;
            }
        }

        return played;
    }

    // Tài Xỉu (game.round, V006: 3 settled, 4 voided): settled rounds — and, asked, voided ones: a void refunds every stake, nets to
    // nothing and has no dice. A settled round whose whole stake came back by balancing (round_player.refund, paid in its settlement) is
    // told apart: the player played nothing (the lead, C2b Q2: the all-games history's "REFUND"); a part of it is only said ("Hoàn").
    private static async Task<List<PlayedRound>> TaiXiuAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, bool withVoided, CancellationToken cancellationToken)
    {
        var rounds = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            $"""
            SELECT r.id, r.game_id, r.sid, r.die1, r.die2, r.die3, p.side, p.stake, coalesce(p.refund, 0), r.status = 4
              FROM game.round AS r
              JOIN game.round_player AS p ON p.round_id = r.id AND p.player_id = $2
             WHERE r.id = ANY($1) AND {Ended("r.status", 3, 4, withVoided)}
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var voided = reader.GetBoolean(9);
            var stake = reader.GetInt64(7);
            var refund = reader.GetInt64(8);
            var played = "Đặt " + HistoryWords.TaiXiuSide(reader.GetInt16(6)) + "(" + HistoryWords.Money(stake) + ")"
                + (refund > 0 ? ", Hoàn " + HistoryWords.Money(refund) : "");
            string? result = null;
            if (!voided)
            {
                var dice = new[] { reader.GetInt16(3), reader.GetInt16(4), reader.GetInt16(5) };
                // TaiXiuBetHistoryItemView.ts:98-100: "5-3-6(Tài)", Tài above 10.
                result = string.Join('-', dice) + "(" + (dice.Sum(die => die) > 10 ? "Tài" : "Xỉu") + ")";
            }

            rounds.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.GameRound, reader.GetInt64(0)),
                reader.GetInt16(1),
                "TX" + Number(reader.GetInt64(2)),
                Number(reader.GetInt64(2)),
                played,
                result,
                0)
            {
                End = voided ? HistoryEnd.Voided : refund == stake ? HistoryEnd.WhollyRefunded : HistoryEnd.Settled,
                Refund = voided ? 0 : refund,
            });
        }

        return rounds;
    }

    // Sicbo (game.sicbo_round, every version — 407, 2407; V014: 3 settled, 4 voided): the player's bets summed per gate.
    private static async Task<List<PlayedRound>> SicboAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, bool withVoided, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            $"""
            SELECT r.id, r.game_id, r.gn, 0::smallint, ARRAY[r.die1, r.die2, r.die3]::smallint[], b.gate, sum(b.amount)::bigint, r.status = 4
              FROM game.sicbo_round AS r
              JOIN game.sicbo_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND {Ended("r.status", 3, 4, withVoided)}
             GROUP BY r.id, r.game_id, r.gn, r.die1, r.die2, r.die3, r.status, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round => new PlayedRound(
            new RoundRef(LedgerReferenceKind.SicboRound, round.Id),
            round.Game,
            "SB" + Number(round.Number),
            Number(round.Number),
            Played(round, HistoryWords.SicboGate),
            round.Voided ? null : HistoryWords.SicboResult(round.Faces),
            0) { End = round.Voided ? HistoryEnd.Voided : HistoryEnd.Settled })];
    }

    // Bầu Cua (game.baucua_round, every version — 16, 12, 2012, 3012; V021: 3 settled, 4 voided).
    private static async Task<List<PlayedRound>> BauCuaAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, bool withVoided, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            $"""
            SELECT r.id, r.game_id, r.gn, 0::smallint, ARRAY[r.die1, r.die2, r.die3]::smallint[], b.gate, sum(b.amount)::bigint, r.status = 4
              FROM game.baucua_round AS r
              JOIN game.baucua_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND {Ended("r.status", 3, 4, withVoided)}
             GROUP BY r.id, r.game_id, r.gn, r.die1, r.die2, r.die3, r.status, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round => new PlayedRound(
            new RoundRef(LedgerReferenceKind.BauCuaRound, round.Id),
            round.Game,
            "BC" + Number(round.Number),
            Number(round.Number),
            Played(round, HistoryWords.BauCuaAnimal),
            // BauCuaController.ts:674-678: the three animals, joined by a comma, no space.
            round.Voided ? null : string.Join(',', round.Faces.Select(HistoryWords.BauCuaAnimal)),
            0) { End = round.Voided ? HistoryEnd.Voided : HistoryEnd.Settled, Detail = new GateStakesDetail(round.Bets, round.Voided ? [] : round.Faces) })];
    }

    // Xóc Đĩa (game.xocdia_round, every version — 14, 9, 2009; V023: 3 settled, 4 voided).
    private static async Task<List<PlayedRound>> XocDiaAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, bool withVoided, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            $"""
            SELECT r.id, r.game_id, r.gn, r.room, ARRAY[r.coin1, r.coin2, r.coin3, r.coin4]::smallint[], b.gate, sum(b.amount)::bigint, r.status = 4
              FROM game.xocdia_round AS r
              JOIN game.xocdia_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND {Ended("r.status", 3, 4, withVoided)}
             GROUP BY r.id, r.game_id, r.gn, r.room, r.coin1, r.coin2, r.coin3, r.coin4, r.status, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round => new PlayedRound(
            new RoundRef(LedgerReferenceKind.XocDiaRound, round.Id),
            round.Game,
            "XD" + Number(round.Number),
            Number(round.Number),
            Played(round, HistoryWords.XocDiaDoor),
            round.Voided
                ? null
                : HistoryWords.XocDiaResult(
                    whiteCount: round.Faces.Count(face => face == 1),
                    doublePairOffered: round.Game == TuLinhGame && TuLinhRoomsWithDoublePair.Contains(round.Room)),
            0) { End = round.Voided ? HistoryEnd.Voided : HistoryEnd.Settled, Detail = new GateStakesDetail(round.Bets, round.Voided ? [] : round.Faces) })];
    }

    // Rồng Hổ (game.rongho_round, every version — 507, 2507; V100: 3 settled, 4 voided): the gates bet, and the gates the two
    // cards won. 🔴 The two versions do NOT share a board: the Dual bundle (507) has seven gates (Games.RongHo.Gates), the Ktek
    // bundle (2507) nineteen (RongHoKtekGates), and the seven they have in common are numbered differently from gate 5 on. Reading a
    // 2507 round with the family's words would name the wrong gate, and a bet on gate 8 or past it would throw and take the whole
    // history page with it — so both the words and the winning gates come from the version that played the round.
    //
    // Only 2507 shows its voided rounds, as the other generation-B games do: no portal of this line opens 507, the Sunwin-era Dual
    // bundle (the comment on ReadAsync), and its rounds are read settled alone.
    private static async Task<List<PlayedRound>> RongHoAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, bool withVoided, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            $"""
            SELECT r.id, r.game_id, r.gn, 0::smallint, ARRAY[r.dragon_card, r.tiger_card]::smallint[], b.gate, sum(b.amount)::bigint, r.status = 4
              FROM game.rongho_round AS r
              JOIN game.rongho_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND {Ended("r.status", 3, 4, withVoided)}
               AND (r.status = 3 OR r.game_id = {RongHoKtekVariant.GameId})
             GROUP BY r.id, r.game_id, r.gn, r.dragon_card, r.tiger_card, r.status, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round => new PlayedRound(
            new RoundRef(LedgerReferenceKind.RongHoRound, round.Id),
            round.Game,
            "RH" + Number(round.Number),
            Number(round.Number),
            Played(round, gate => HistoryWords.RongHoGate(round.Game, gate)),
            // RHViewController.ts:707-711: the gates the round won, by name, joined by ", ".
            round.Voided ? null : string.Join(", ", RongHoWinning(round).Select(gate => HistoryWords.RongHoGate(round.Game, (short)gate))),
            0) { End = round.Voided ? HistoryEnd.Voided : HistoryEnd.Settled })];
    }

    // The gates a Rồng Hổ round won, by its version's own board and paytable.
    private static IReadOnlyList<int> RongHoWinning(GatedRound round)
    {
        var coup = new RongHoCoup(RongHoCard.OfKind(round.Faces[0]), RongHoCard.OfKind(round.Faces[1]));
        return round.Game == RongHoKtekVariant.GameId ? RongHoKtekGates.Winning(coup) : RongHoGates.Winning(coup);
    }

    // Aviator (game.aviator_round: 506, 2506; V200: 3 settled, 4 voided): what the player staked, and the rate the bird reached. A voided
    // round has no result to say — it may have been voided in flight, its crash rate never reached. Its bets still open were refunded, but
    // one cashed out before the void kept its win (AviatorRoundStore.VoidAsync): a round of the player's with such a bet is told by its net,
    // not as voided (the lead, C2b Q3: "Huỷ" would hide what it won).
    private static async Task<List<PlayedRound>> AviatorAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, bool withVoided, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT r.id, r.game_id, r.gn, sum(b.stake)::bigint, r.crash_rate, r.status = 4, bool_or(b.status = 2),
                   max(b.cash_rate) FILTER (WHERE b.status = 2), coalesce(sum(b.stake) FILTER (WHERE b.status = 4), 0)::bigint
              FROM game.aviator_round AS r
              JOIN game.aviator_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND {Ended("r.status", 3, 4, withVoided)}
             GROUP BY r.id, r.game_id, r.gn, r.crash_rate, r.status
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
            var voided = reader.GetBoolean(5);
            var rate = voided ? 0 : reader.GetInt32(4);
            // A round voided with no bet of the player's cashed out is a voided line, which keeps the stake it was placed with; one with a
            // cash-out is told by its net, and the bets the void gave back were never played.
            var voidedLine = voided && !reader.GetBoolean(6);
            played.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.AviatorRound, reader.GetInt64(0)),
                reader.GetInt16(1),
                "AV" + Number(reader.GetInt64(2)),
                Number(reader.GetInt64(2)),
                "Cược " + HistoryWords.Money(reader.GetInt64(3)),
                voided ? null : string.Create(CultureInfo.InvariantCulture, $"x{rate / 100}.{rate % 100:00}"),
                0)
            {
                End = voidedLine ? HistoryEnd.Voided : HistoryEnd.Settled,
                Detail = new CashOutDetail(reader.GetInt64(2), reader.IsDBNull(7) ? null : reader.GetInt32(7)),
                Refund = voidedLine ? 0 : reader.GetInt64(8),
            });
        }

        return played;
    }

    // Baccarat (game.baccarat_round, every version - Kim Tài 420, Classic 2420; V150: 3 settled, 4 voided): the gates bet, and the gates the coup
    // won. Faces holds the Player's cards, then the Banker's, after how many the Player has. A voided round HAS a coup in its row -
    // the cards are dealt at the open and the column is NOT NULL - but it never revealed one, so it shows no result.
    private static async Task<List<PlayedRound>> BaccaratAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, bool withVoided, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            $"""
            SELECT r.id, r.game_id, r.gn, cardinality(r.player_cards)::smallint, r.player_cards || r.banker_cards, b.gate, sum(b.amount)::bigint,
                   r.status = 4
              FROM game.baccarat_round AS r
              JOIN game.baccarat_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND {Ended("r.status", 3, 4, withVoided)}
             GROUP BY r.id, r.game_id, r.gn, r.player_cards, r.banker_cards, r.status, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round =>
        {
            var cards = round.Faces.Select(code => new BaccaratCard(code)).ToList();
            return new PlayedRound(
                new RoundRef(LedgerReferenceKind.BaccaratRound, round.Id),
                round.Game,
                "BA" + Number(round.Number),
                Number(round.Number),
                Played(round, HistoryWords.BaccaratGate),
                round.Voided
                    ? null
                    : string.Join(
                        ", ",
                        BaccaratGates.Winning(BaccaratOutcome.Of(new BaccaratCoup(cards[..round.Room], cards[round.Room..])))
                            .Select(gate => HistoryWords.BaccaratGate((short)gate))),
                0) { End = round.Voided ? HistoryEnd.Voided : HistoryEnd.Settled };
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
                   s.free_spin, s.bonus_multiplier IS NOT NULL, s.free_spins_won, s.multiplier, s.stake, s.lines, s.paid_lines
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
                game,
                HistoryWords.SlotCodeOf(game) + Number(reader.GetInt64(0)),
                Number(reader.GetInt64(0)),
                free ? "Quay miễn phí" + HistoryWords.Times(reader.GetInt16(9)) : "Cược " + HistoryWords.Money(reader.GetInt64(2)),
                HistoryWords.SlotResult(game, symbols, reader.GetInt32(4), reader.GetBoolean(5))
                    + HistoryWords.SlotExtras(
                        reader.GetBoolean(7),
                        awarded,
                        awarded > 0 ? HistoryWords.ChainMultiplier(game, symbols, reader.GetInt64(10), reader.GetFieldValue<short[]>(11), free) : 1),
                0)
            {
                SpinStake = free ? 0 : reader.GetInt64(2),
                Detail = new SpinLinesDetail(reader.GetFieldValue<short[]>(11), reader.GetFieldValue<short[]>(12)),
            });
        }

        return spins;
    }

    // game.plinko_spin.kind (V890): 1 a paid spin, 2 the mini game a won "Thử Vận May" opened.
    private const short PlinkoPaidSpin = 1;

    // Plinko (game.plinko_spin, V890): a spin is ONE ledger transaction - its bet, its balls, its lucky wheel, its mini games and its
    // jackpot (docs/cong/go88/HOP-DONG-PLINKO.md §9) - so a row exists only once the spin has settled: there is no spin to wait for and
    // none is ever voided. A spin's stake comes from its own row, as a slot spin's does, because the ledger nets the bet and the win on
    // the main account. The mini game a won "Thử Vận May" opened (kind 2) staked nothing: its SpinStake is 0, so no quest counts it
    // (GameHistory.ReadEndedRoundsAsync), while the all-games history shows what it paid.
    private static async Task<List<PlayedRound>> PlinkoSpinsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var spins = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            """
            SELECT s.id, s.game_id, s.kind, s.stake, s.balls, s.total_bet, s.steps, s.wheel_bp, s.mini, s.bins_won, s.wheel_won, s.jackpot_won
              FROM game.plinko_spin AS s
             WHERE s.id = ANY($1) AND s.player_id = $2
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var id = reader.GetInt64(0);
            var paid = reader.GetInt16(2) == PlinkoPaidSpin;
            var stake = reader.GetInt64(3);
            var totalBet = reader.GetInt64(5);
            var wheelBp = await reader.IsDBNullAsync(7, cancellationToken).ConfigureAwait(false) ? (int?)null : reader.GetInt32(7);
            var mini = await reader.IsDBNullAsync(8, cancellationToken).ConfigureAwait(false)
                ? null
                : PlinkoMiniJson.Rebuild(PlinkoMiniJson.Read(reader.GetString(8)), stake);
            var jackpot = reader.GetInt64(11);
            spins.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.PlinkoSpin, id),
                reader.GetInt16(1),
                "PK" + Number(id),
                Number(id),
                paid ? "Cược " + HistoryWords.Money(totalBet) : "Thử vận may",
                HistoryWords.PlinkoResult(reader.GetFieldValue<short[]>(6), wheelBp, mini, jackpot > 0),
                0)
            {
                SpinStake = paid ? totalBet : 0,
                Detail = new PlinkoDetail(
                    stake,
                    reader.GetInt16(4),
                    reader.GetInt64(9),
                    reader.GetInt64(10),
                    [.. mini?.First.Levels.Select(level => level.Paid) ?? []],
                    [.. mini?.Second?.Levels.Select(level => level.Paid) ?? []],
                    jackpot),
            });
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
                game,
                HistoryWords.SlotCodeOf(game) + Number(reader.GetInt64(2)) + " X2",
                Number(reader.GetInt64(2)),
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
                reader.GetInt16(1),
                "TD" + Number(id),
                Number(id),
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
                   s.extra_level,
                   bool_or(t.command = 6)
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
                game,
                HistoryWords.Cc30CodeOf(game) + Number(id),
                Number(id),
                "Cược " + HistoryWords.Money(reader.GetInt64(2)),
                HistoryWords.Cc30Result(game, reader.GetBoolean(3), reader.GetInt32(4), reader.GetBoolean(6), reader.GetFieldValue<short[]>(5), reader.GetInt32(7), reader.GetInt32(8), reader.GetInt16(9), reader.GetBoolean(10)),
                0));
        }

        return sessions;
    }

    // Đào Vàng (game.daovang_session: 607): sessions that ended; an open one has no result yet. Its line carries the session as its own
    // history reads it, so the all-games cell can print the factor the player ended at (showDetailDaoVang, T626/LSCAllItem.ts:256-273).
    private static async Task<List<PlayedRound>> DaoVangAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, CancellationToken cancellationToken)
    {
        var sessions = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            """
            SELECT s.id, s.game_id, s.stake, s.mines, s.gold, s.held, s.status, s.auto_taken, s.started_at
              FROM game.daovang_session AS s
             WHERE s.id = ANY($1) AND s.player_id = $2 AND s.status <> 1
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var id = reader.GetInt64(0);
            var blown = reader.GetInt16(6) == 3;
            var gold = reader.GetInt16(4);
            var autoTaken = reader.GetBoolean(7);
            var line = new DaoVangSessionLine(
                id,
                reader.GetInt64(2),
                reader.GetInt16(3),
                gold,
                reader.GetInt64(5),
                blown,
                autoTaken,
                reader.GetFieldValue<DateTimeOffset>(8));
            sessions.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.DaoVangSession, id),
                reader.GetInt16(1),
                "DV" + Number(id),
                Number(id),
                "Đặt " + HistoryWords.Money(line.Stake),
                blown ? "trúng bom" : Number(gold) + " cục vàng" + (autoTaken ? ", nhận tự động" : ""),
                0)
            {
                Detail = new DaoVangDetail(line),
            });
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
                reader.GetInt16(1),
                "CA" + Number(id),
                Number(id),
                "Bắn " + HistoryWords.Money(reader.GetInt64(3)) + " phát, Đặt " + HistoryWords.Money(reader.GetInt64(2)),
                null,
                0));
        }

        return sessions;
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
            SELECT r.id, r.game_id, r.gn, 0::smallint, ARRAY[r.result], b.gate, sum(b.amount)::bigint, false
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
            round.Game,
            "RL" + Number(round.Number),
            Number(round.Number),
            Played(round, HistoryWords.RouletteGate),
            Number(round.Faces[0]),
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
                reader.GetInt16(1),
                "KN" + Number(reader.GetInt64(2)),
                Number(reader.GetInt64(2)),
                "Đặt " + string.Join(", ", parts),
                "Tổng " + Number(balls.Sum(ball => (long)ball)) + " (" + string.Join(" ", balls.Select(ball => Number(ball))) + ")",
                0));
        }

        return rounds;
    }

    // The live games (game.live_bet_round: 313, 320-324, 327, 328, 435, 2305, 2306 — one money layer, docs/THIET-KE-LIVE.md §5.11; V356:
    // 3 settled, 4 voided): the gates the player bet, summed per gate, and the Dealer's result, in the words of the game's own rules
    // (ILiveRules.GateWords, ResultWords). The number is the Dealer's round, as the table shows it. A voided round has no result.
    private static async Task<List<PlayedRound>> LiveAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long playerId,
        long[] ids,
        ILiveRulesCatalog liveRules,
        bool withVoided,
        CancellationToken cancellationToken)
    {
        var rows = new List<(long Id, short Game, long Session, string? Result, bool Voided, List<(short Gate, long Amount)> Bets)>();
        await using (var command = Command(
                         connection,
                         transaction,
                         $"""
                         SELECT r.id, r.game_id, r.session_id, r.result_raw, b.gate, sum(b.amount)::bigint, r.status = 4
                           FROM game.live_bet_round AS r
                           JOIN game.live_bet AS b ON b.round_id = r.id AND b.player_id = $2
                          WHERE r.id = ANY($1) AND {Ended("r.status", 3, 4, withVoided)}
                          GROUP BY r.id, r.game_id, r.session_id, r.result_raw, r.status, b.gate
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
                    // A voided round's result is none: it may hold a result read too late (V356 void_reason 2), never told.
                    var voided = reader.GetBoolean(6);
                    rows.Add((id, reader.GetInt16(1), reader.GetInt64(2), voided ? null : reader.GetString(3), voided, []));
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
                round.Game,
                HistoryWords.LiveCodeOf(round.Game) + Number(round.Session),
                Number(round.Session),
                "Đặt " + string.Join(", ", round.Bets.Select(bet =>
                    (rules?.GateWords(bet.Gate) ?? "Cửa " + Number(bet.Gate)) + "(" + HistoryWords.Money(bet.Amount) + ")")),
                round.Result is null ? null : rules?.ResultWords(round.Result) ?? round.Result,
                0)
            {
                End = round.Voided ? HistoryEnd.Voided : HistoryEnd.Settled,
                Detail = new LiveGatesDetail([.. round.Bets.Select(bet => bet.Gate)], round.Result),
            };
        })];
    }

    // Xì Dách (game.xidach_round, every version; V260: 4 settled, 6 voided — before the deal, no cards): the gates the player bet, summed
    // over its hands, and the dealer's hand in the game's words. A round nobody staked on (5) has no bet of the player's.
    private static async Task<List<PlayedRound>> XiDachAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, bool withVoided, CancellationToken cancellationToken)
    {
        var rows = await GatedRowsAsync(
            connection,
            transaction,
            $"""
            SELECT r.id, r.game_id, r.gn, 0::smallint, r.dealer_cards, b.gate, sum(b.amount)::bigint, r.status = 6
              FROM game.xidach_round AS r
              JOIN game.xidach_bet AS b ON b.round_id = r.id AND b.player_id = $2
             WHERE r.id = ANY($1) AND {Ended("r.status", 4, 6, withVoided)}
             GROUP BY r.id, r.game_id, r.gn, r.dealer_cards, r.status, b.gate
             ORDER BY r.id, b.gate
            """,
            ids,
            playerId,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(round => new PlayedRound(
            new RoundRef(LedgerReferenceKind.XiDachRound, round.Id),
            round.Game,
            "XH" + Number(round.Number),
            Number(round.Number),
            Played(round, HistoryWords.XiDachGate),
            round.Voided ? null : "Nhà cái " + HistoryWords.XiDachHand(round.Faces),
            0) { End = round.Voided ? HistoryEnd.Voided : HistoryEnd.Settled })];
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
                game,
                HistoryWords.RoundCode(game) + Number(reader.GetInt64(2)),
                Number(reader.GetInt64(2)),
                "Nổ hũ " + HistoryWords.JackpotGate(game, reader.GetInt16(3)),
                null,
                0));
        }

        return pops;
    }

    /// <summary>
    /// The pops a player shared as a real player, as the server's own reckoning (GameHistory.ReadRoundsAsync: the golden board, the big-win
    /// mail) and the generation-B all-games history read them — each with its game and its round's number, and nothing of the popup's
    /// words: a pop's round code and gate are named only for the games the history popup shows (<see cref="HistoryWords.RoundCode"/>,
    /// <see cref="HistoryWords.JackpotGate"/>), and they throw for any other — Tài Xỉu's own pop (100) among them. The same pops as
    /// <see cref="JackpotPopsAsync"/> reads; its line says "Nổ hũ" and no gate: its gate and its round's number are in its
    /// <see cref="PopDetail"/>, which the all-games cells name in their own words (ticket C, C2b-2).
    /// </summary>
    public static async Task<List<PlayedRound>> PopRoundsAsync(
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
            var number = Number(reader.GetInt64(2));
            pops.Add(new PlayedRound(new RoundRef(LedgerReferenceKind.JackpotPop, reader.GetInt64(0)), reader.GetInt16(1), number, number, "Nổ hũ", null, 0)
            {
                Detail = new PopDetail(reader.GetInt64(2), reader.GetInt16(3)),
            });
        }

        return pops;
    }

    // The card tables (game.card_round; V013: 2 settled, 3 voided — every hold given back whole —, 4 quarantined): settled rounds the player
    // sat in; the client names no result, only the amounts. A round of the hold model is referred to as kind 3, one of the table-stack model
    // (2005 Liêng, 2007 Xì Tố, Poker 6) as kind 9 (V050): each kind reads its own model's rounds alone. The line's stake is the table's
    // (TableStake), what the line says the player staked. A voided hold-model round, asked: its hold left the main account and came back
    // (the lead, C2b Q8). A table-stack void moves nothing (CardTableStore.Stack.cs: no transaction), so it is never asked for.
    private static async Task<List<PlayedRound>> CardTablesAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, short kind, long[] ids, bool withVoided, CancellationToken cancellationToken)
    {
        var rounds = new List<PlayedRound>();
        var model = kind == LedgerReferenceKind.TableStackRound ? TableStackModel : HoldModel;
        await using var command = Command(
            connection,
            transaction,
            $"""
            SELECT r.id, r.game_id, r.stake, r.status = 3
              FROM game.card_round AS r
              JOIN game.card_round_seat AS s ON s.round_id = r.id AND s.player_id = $2
             WHERE r.id = ANY($1) AND {Ended("r.status", 2, 3, withVoided && model == HoldModel)} AND r.money_model = {model}
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var game = reader.GetInt16(1);
            var stake = reader.GetInt64(2);
            rounds.Add(new PlayedRound(
                new RoundRef(kind, reader.GetInt64(0)),
                game,
                HistoryWords.CardCodeOf(game) + Number(reader.GetInt64(0)),
                Number(reader.GetInt64(0)),
                "Cược bàn " + HistoryWords.Money(stake),
                null,
                0) { TableStake = stake, End = reader.GetBoolean(3) ? HistoryEnd.Voided : HistoryEnd.Settled });
        }

        return rounds;
    }

    /// <summary>
    /// Number Game 609 (V900): a round of three windows, each window with its own positions. One line a ROUND, of all the player staked
    /// across its windows — the Warrior bet of the first window among the third's. A round is settled (3) or voided (4) as a whole.
    /// </summary>
    private static async Task<List<PlayedRound>> NumberGameRoundsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long playerId,
        short kind,
        long[] ids,
        bool withVoided,
        CancellationToken cancellationToken)
    {
        var rounds = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            $"""
            SELECT r.id, r.game_id, r.counter, sum(p.stake)::bigint, r.status = 4,
                   (SELECT string_agg(b.ball::text, '-' ORDER BY b.segment)
                      FROM game.number_game_segment AS b
                     WHERE b.round_id = r.id AND b.status = 3)
              FROM game.number_game_round AS r
              JOIN game.number_game_segment AS s ON s.round_id = r.id
              JOIN game.number_game_round_player AS p ON p.segment_id = s.id AND p.player_id = $2
             WHERE r.id = ANY($1) AND {Ended("r.status", 3, 4, withVoided)}
             GROUP BY r.id, r.game_id, r.counter, r.status
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var number = Number(reader.GetInt64(2));
            var voided = reader.GetBoolean(4);
            // The three balls as the client writes them, "40-60-10": only a settled window's ball may go out (contract §3.4), and a voided
            // round drew none. The all-games cell shows this text (vgnb_1002 is in allowShowGameYourBet, T607/RMCGameYourBetOK.ts:16).
            var balls = voided || reader.IsDBNull(5) ? null : reader.GetString(5);
            rounds.Add(new PlayedRound(
                new RoundRef(kind, reader.GetInt64(0)), reader.GetInt16(1), number, number, "Đặt " + HistoryWords.Money(reader.GetInt64(3)), balls, 0)
            {
                End = voided ? HistoryEnd.Voided : HistoryEnd.Settled,
            });
        }

        return rounds;
    }

    /// <summary>A family whose round and each player's stake in it are a table each, keyed alike (V690, V750, V790): what it reads of a round.</summary>
    /// <param name="Rounds">The round table: <c>id</c>, <c>game_id</c>, <c>counter</c> (the "#" its game shows), <c>status</c>.</param>
    /// <param name="Players">The player's row of a round: <c>round_id</c>, <c>player_id</c>, <c>stake</c> (all the player staked on it).</param>
    /// <param name="Settled">The round table's status of a settled round.</param>
    /// <param name="Voided">The round table's status of a voided round.</param>
    private sealed record StakedFamily(string Rounds, string Players, short Settled, short Voided);

    // Bát Môn 601 (V750), Tam Hoa 602 (V790), Hắc Hồng 610 (V920), Cò Quay Nga 611 (V930), Long Tu 612 (V940), Keno 2415 (V690):
    // status 3 is settled in each, 4 voided.
    private static readonly StakedFamily BatMonRounds = new("game.batmon_round", "game.batmon_round_player", 3, 4);
    private static readonly StakedFamily TamHoaRounds = new("game.tamhoa_round", "game.tamhoa_round_player", 3, 4);
    private static readonly StakedFamily HacHongRounds = new("game.hachong_round", "game.hachong_round_player", 3, 4);
    private static readonly StakedFamily RussianRouletteRounds = new("game.russianroulette_round", "game.russianroulette_round_player", 3, 4);
    private static readonly StakedFamily LongTuRounds = new("game.longtu_round", "game.longtu_round_player", 3, 4);
    private static readonly StakedFamily KenoTwentyOfEightyRounds = new("game.keno_twenty_of_eighty_round", "game.keno_twenty_of_eighty_round_player", 3, 4);

    // The generation-B games of one stake a round — Bát Môn, Tam Hoa, Hắc Hồng, Cò Quay Nga, Long Tu, Keno 2415: settled rounds the player
    // staked on, the round's number as its game shows it (its counter). Their lines say what was staked and no result: the all-games
    // history shows none of their text (their client ids are not in its allowShowGameYourBet, T607/RMCGameYourBetOK.ts:4-33). Long Tu's own
    // history reads its rounds again, cell by cell, for the game's popup (SimmsJsonRest.LongTuHistory.cs); this line is the lobby's
    // one-liner for them.
    private static async Task<List<PlayedRound>> StakedRoundsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long playerId,
        short kind,
        StakedFamily family,
        long[] ids,
        bool withVoided,
        CancellationToken cancellationToken)
    {
        var rounds = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            $"""
            SELECT r.id, r.game_id, r.counter, p.stake, r.status = {family.Voided}
              FROM {family.Rounds} AS r
              JOIN {family.Players} AS p ON p.round_id = r.id AND p.player_id = $2
             WHERE r.id = ANY($1) AND {Ended("r.status", family.Settled, family.Voided, withVoided)}
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var number = Number(reader.GetInt64(2));
            rounds.Add(new PlayedRound(
                new RoundRef(kind, reader.GetInt64(0)), reader.GetInt16(1), number, number, "Đặt " + HistoryWords.Money(reader.GetInt64(3)), null, 0)
            {
                End = reader.GetBoolean(4) ? HistoryEnd.Voided : HistoryEnd.Settled,
            });
        }

        return rounds;
    }

    // Lô Đề (game.lode_draw: 302, 303, 2303 — one reference kind, 13; V130: 3 settled, 4 voided — every ticket's cost given back): settled
    // draws the player bought tickets for, all its tickets' cost, the draw's key as its game shows it ("yyyyMMdd-NNNN") and its stream, the
    // line the client names apart (2303: "1", "3", "5" minutes). No result: the all-games history's case for Siêu Tốc (mn_1005..1007,
    // T625/LSCAllItem.ts:144-154) cuts a ticket's own text, which a draw's line of several tickets does not have (C2b).
    private static async Task<List<PlayedRound>> LoDeDrawsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, long[] ids, bool withVoided, CancellationToken cancellationToken)
    {
        var draws = new List<PlayedRound>();
        await using var command = Command(
            connection,
            transaction,
            $"""
            SELECT d.id, d.game_id, d.draw_key, d.stream, count(*)::integer, sum(t.cost)::bigint, d.status = 4
              FROM game.lode_draw AS d
              JOIN game.lode_ticket AS t ON t.draw_id = d.id AND t.player_id = $2
             WHERE d.id = ANY($1) AND {Ended("d.status", 3, 4, withVoided)}
             GROUP BY d.id, d.game_id, d.draw_key, d.stream, d.status
            """,
            ids,
            playerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var key = reader.GetString(2);
            draws.Add(new PlayedRound(
                new RoundRef(LedgerReferenceKind.LoDeDraw, reader.GetInt64(0)),
                reader.GetInt16(1),
                key,
                key,
                "Đặt " + Number(reader.GetInt32(4)) + " vé(" + HistoryWords.Money(reader.GetInt64(5)) + ")",
                null,
                0) { Line = reader.GetString(3), End = reader.GetBoolean(6) ? HistoryEnd.Voided : HistoryEnd.Settled });
        }

        return draws;
    }

    /// <summary>One round of a gated game with what the player put on each gate; a voided one has no faces.</summary>
    private sealed record GatedRound(long Id, short Game, long Number, short Room, short[] Faces, bool Voided, List<(short Gate, long Amount)> Bets);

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
                // The columns: id, game, number, room, faces (NULL for a voided round), gate, amount, voided.
                var voided = reader.GetBoolean(7);
                rounds.Add(new GatedRound(
                    id, reader.GetInt16(1), reader.GetInt64(2), reader.GetInt16(3), voided ? [] : reader.GetFieldValue<short[]>(4), voided, []));
            }

            rounds[^1].Bets.Add((reader.GetInt16(5), reader.GetInt64(6)));
        }

        return rounds;
    }

    private static string Played(GatedRound round, Func<short, string> door) =>
        "Đặt " + string.Join(", ", round.Bets.Select(bet => door(bet.Gate) + "(" + HistoryWords.Money(bet.Amount) + ")"));

    /// <summary>The condition a reader keeps a round by: its settled status, and its voided one too when asked. Constants alone, never input.</summary>
    private static string Ended(string status, short settled, short voided, bool withVoided) => withVoided
        ? string.Create(CultureInfo.InvariantCulture, $"{status} IN ({settled}, {voided})")
        : string.Create(CultureInfo.InvariantCulture, $"{status} = {settled}");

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

    /// <summary>
    /// The "Dịch Vụ" of a game: the client's names (InvitePopup.ts:68-82) for 1; the client has none in words for Tài Xỉu and
    /// Sicbo.
    /// </summary>
    public static string ServiceOf(long gameId) => gameId switch
    {
        100 => "Tài Xỉu",
        407 => "Sicbo",
        507 => "Rồng Hổ",
        506 => "Sun Phụng",
        420 => "Baccarat",
        206 => "Trên Dưới",
        427 => "Roulette",
        415 => "Keno",
        422 => "Xì Dách Hoàng Gia",  // the client's own name for the game (Config3966.ts:299, USER_BLOCKED)
        // Keno's two jackpots pop under their pool's id, gid × 10 + tier (V243): game.jackpot_pop.game_id is 4156 or 4158.
        4156 or 4158 => "Keno",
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
        // the C5 Xóc Đĩa (321) "Techplay".
        320 => "Rồng Hổ Live",
        321 => "Xóc Đĩa Techplay",
        322 => "Sicbo Live",
        323 => "Bầu Cua Live",
        324 => "Baccarat Live",
        327 => "Tài Xỉu Jackpot",
        328 => "Baccarat Long Bảo",
        313 => "Volta",
        435 => "Roulette Live",   // the C5 Roulette table; its rules picture says "ROULETTE" (sprites/BigAtlas/Tut.png), 427 is "Roulette"
        // The Hitclub and Go88 versions (the lead, 2026-12-18): the name their clients show a player, alike in both — first the target of
        // gameNameConvert (T606/GamePlayManager.ts, Go88 :N, Hitclub :N+1), then the invite's (PIJR: PopupInveteJoinRoom.ts, Go88 T641,
        // Hitclub T642, same lines) or the big-win ticker's (BCB: T602/BroadCastBigWin.ts), last the lobby jackpot table's gameName
        // (backend/src/Platform.Api/Dialects/SimmsJson/Lobby/*.capturedLobby.json), each word capitalised. The all-games history's
        // game_name, the one line gameNameConvert renames (LSCAllItem.ts:50 → getNameGame, GamePlayManager.ts:975-977), sends the key
        // where the client has one (SimmsJsonRest.AllGamesHistory.cs), so the cell shows the target written beside it here; elsewhere it
        // sends this name, which getNameGame passes through as it is.
        2001 => "Tiến Lên Đếm Lá",       // PIJR:64
        3001 => "Tiến Lên MN",           // PIJR:67
        2002 => "Sâm Lốc",               // PIJR:70
        604 => "Cào Rùa",                // PIJR:73
        2004 => "Mậu Binh",              // PIJR:76
        603 => "Catte",                  // PIJR:79
        2005 => "Liêng",                 // PIJR:82
        2007 => "Xì Tố",                 // PIJR:88
        2008 => "Phỏm",                  // PIJR:91
        2009 => "Xóc Đĩa",               // PIJR:94
        2012 => "Bầu Cua",               // PIJR:97
        2422 => "Xì Dách",               // gameNameConvert "Xi Dach" (Go88 :151); PIJR:104
        2100 => "Tài Xỉu MD5",           // gameNameConvert "Tài Xỉu KCB" (Go88 :144); BCB:26
        2305 => "Tài Xỉu Livestream",    // gameNameConvert "Tài Xỉu Live" (Go88 :150)
        2306 => "Xóc Đĩa Livestream",    // gameNameConvert "Xóc Đĩa Live" (Go88 :149)
        602 => "Tam Quốc Đại Chiến",     // gameNameConvert "Tam Hoa" (Go88 :156); the lobby's tile says "Tam Quốc"
        610 => "Hắc Hồng",               // the client writes the name nowhere (its tile is the sprite "hachong"): the lead's, 2026-12-27
        612 => "Long Tu",                // the client writes the name nowhere either (its tile is the sprite "longtu", go88.capturedLobby.json :2319)
        2400 => "Tỷ Phú Đại Dương",      // gameNameConvert "TiPhuDaiDuong" (Go88 :132); the lobby's gameName of ktf_1999 (go88 :15)
        2202 => "Kim Cương",             // T089/KimCuongController.ts:366; the lobby's gameName of vgmn_202 (go88 :65)
        2204 => "Thần Tài",              // the lobby's gameName of vgs_204 (go88 :49)
        606 => "Tây Du Ký",              // the lobby jackpot table's gameName of vgs_218, "Tây du ký" (both captures)
        605 => "Mèo Tài Lộc",            // the lobby's tile vgmn_224, name "MeoTaiLoc" (go88 :908, hitclub :941)
        2506 => "Aviator",               // the lobby's gameName of vgmn_221 (go88 :202, hitclub :192)
        601 => "Bát Môn",                // the lobby's gameName of vgmn_99 (hitclub :248)
        611 => "Cò Quay Nga",            // the lobby's gameName of vgmn_98 (go88 :258, hitclub :264); gameNameConvert has no key for it
        2415 => "Keno",                  // T063/GameDefine.ts:86
        2303 => "Lô Đề Siêu Tốc",        // gameNameConvert "Lô đề 1 phút" (Go88 :153) without its minutes, as MaintenanceWords.NameOf
        3012 => "Bầu Cua Bonus",         // the client has no words for it: the lead's, after its GAME.BAUCUA_BONUS
        4012 => "Bầu Cua Mini",          // the lobby's gameName of ktmn_5998, "Bầu cua mini" (go88 and hitclub), each word capitalised
        607 => "Đào Vàng",               // the client's own words for the game (T091/MineSweeperController.ts:642, both portals)
        608 => "Plinko",                 // the lobby's gameName of vgs_270 (go88 :241, hitclub :231); gameNameConvert has no key for it
        609 => "Number Game",            // the lobby's gameName of vgnb_1002 ("Number game", go88 :1681), each word capitalised
        620 => "The Witcher",           // the lobby's gameName of kts_9985 (go88 :106, hitclub :106)
        621 => "Hắc Thoại Ngộ Không", // the lobby's gameName of kts_9831, its line break taken out (go88 :192, hitclub :182)
        622 => "Sắc Xuân Chợ Tết",     // the lobby's gameName of kts_9906, "Sắc xuân chợ tết" (go88 :403, hitclub :162), each word capitalised
        623 => "Linh Châu Ất Tỵ",        // the lobby's gameName of kts_9848 (go88 :183, hitclub :173), icon linhchauatty
        624 => "Ăn Khế Trả Vàng",       // gameNameConvert "AKTV:An Khe Tra Vang" (Go88 :128, Hitclub :129); the lobby's tile says "AKTV"
        625 => "Sơn Tinh Thuỷ Tinh",     // the lobby's gameName of kts_9999, "Sơn tinh thuỷ tinh" (go88 :116, hitclub :116), each word capitalised
        629 => "Cung Hỷ Phát Tài",       // gameNameConvert "FortuneGong:FortuneGong" (Go88 :141, Hitclub :142); the lobby's tile says "FortuneGong"
        627 => "Ngũ Long",               // the lobby jackpot table's gameName of kts_9987 (both captures); gameNameConvert has no key for it
        628 => "Kho Báu Tứ Linh",        // the lobby's gameName of kts_9991, "Kho báu tứ linh" (go88 and hitclub), each word capitalised
        630 => "Bí Mật Cleopatra",       // gameNameConvert "AiCap:Bi Mat Cleopatra" (T606/GamePlayManager.ts:134, both portals)
        631 => "Nhịp Điệu Sân Cỏ",     // the lobby's gameName of kts_9710 (go88 :266, hitclub :272); gameNameConvert has no key for it
        632 => "Thỏ Ngố",               // the lobby's gameName of kts_9697 (go88 :136, hitclub :2646); gameNameConvert has no key for it
        633 => "Khủng Long",            // the lobby's gameName of kts_9809 (go88 :2412, hitclub :1035); gameNameConvert has no key for it
        634 => "Sư Tử Hộ Vệ",           // the lobby's name of the tile kts_9775, "Su Tu Ho Ve" (go88 :2451, hitclub :2483); gameNameConvert has no key for it
        635 => "Kho Báu Aztec",          // the client's own word for gp-slot-aztec, "Treasures of Aztec" (T606/GamePlayManager.ts:157), put in Vietnamese; the lobby's tile carries no gameName and gameNameConvert no key
        2407 => "Sicbo Dragon",          // the client's own word for ktrng_3998 (H T643/MessageCardGameHandler.ts:161, G T642:163); gameNameConvert has no key for it
        2420 => "Baccarat",              // the lobby's gameName of ktrng_3997 (go88 :1597, hitclub :1692); gameNameConvert's "Baccarat Game Center" is Kim Tài 420's
        2507 => "Rồng Hổ",               // the lobby's name of the tile ktrng_3919, "RongHo" (both captures); its GAMEID and gameNameConvert have no line for it
        3407 => "Sicbo Super",           // the client's own word for ktrng_3932 (H T643/MessageCardGameHandler.ts:162, G T642:164), the lobby's "sicboSuper"; gameNameConvert has no key for it
        _ => "Game bài",
    };

    /// <summary>The two letters of a live game's round code (docs/THIET-KE-LIVE.md §5.11: the history's own, one per game).</summary>
    public static string LiveCodeOf(long gameId) => gameId switch
    {
        320 => "LR",
        321 => "LD",
        322 => "LC",
        323 => "LB",
        324 => "LA",
        327 => "LK",
        328 => "LG",
        313 => "VT",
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
        620 => "WT",
        621 => "NK",
        623 => "AT",      // Ất Tỵ: "LC" of Linh Châu is already Xóc Đĩa Live's (LiveCodeOf 322), and no two codes repeat
        624 => "AK",
        625 => "ST",
        622 => "SX",
        629 => "CH",
        627 => "NL",
        628 => "TL",
        630 => "CL",
        631 => "ND",
        632 => "TN",
        633 => "KL",
        634 => "SH",
        635 => "AZ",
        _ => throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not a cc30 slot."),
    };

    /// <summary>
    /// What a cc30 slot session opened, in its version's words (Info_3.png and Info_4.png of the Witcher: its free game and
    /// "Săn Tiền Thưởng"), or null for a session that opened nothing and popped nothing: its bet and its net say it all.
    /// </summary>
    /// <param name="picked">A pick was played (mg): a version with a mini game of its own.</param>
    /// <param name="option">The free option chosen (fo), 0 for none.</param>
    /// <param name="freeSpins">A free spin was played (fg).</param>
    /// <param name="tiers">The pools it popped, in the order they popped (JackpotTier: 1 Mini ... 4 Grand).</param>
    /// <param name="respins">The respins played (rg).</param>
    /// <param name="freeSteps">The free spins played (fg), for a version that counts them.</param>
    /// <param name="extraLevel">The session's extra level, for a version whose levels mean something of their own.</param>
    /// <param name="gamble">The session is a gamble round of its own (a <c>gg</c> step), not a spin.</param>
    public static string? Cc30Result(short gameId, bool picked, int option, bool freeSpins, short[] tiers, int respins = 0, int freeSteps = 0, int extraLevel = 0, bool gamble = false) => gameId switch
    {
        620 => WitcherResult(freeSpins, tiers),
        621 => NgoKhongResult(freeSpins, tiers),
        623 => LinhChauResult(freeSpins, tiers),
        624 => AnKheTraVangResult(picked, option, freeSpins, tiers),
        625 => SonTinhThuyTinhResult(picked, freeSpins, tiers),
        622 => SacXuanChoTetResult(freeSpins, tiers),
        629 => CungHyPhatTaiResult(freeSpins, tiers),
        627 => NguLongResult(freeSpins, tiers, freeSteps),
        628 => TuLinhResult(option, freeSpins, tiers, freeSteps),
        630 => CleopatraResult(gamble, freeSpins, picked, tiers),
        631 => PitchRhythmResult(freeSpins, tiers),
        632 => ThoNgoResult(freeSpins, tiers),
        633 => KhungLongResult(freeSpins),
        634 => GuardianLionsResult(freeSpins, tiers, respins),
        635 => AztecResult(freeSpins, extraLevel),
        _ => throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not a cc30 slot."),
    };

    // Hắc Thoại Ngộ Không's free game ("Vòng Quay Miễn Phí", 9831_Info_2.png) and its one jackpot, won by killing all six Yêu Vương
    // ("Thu thập đủ Lục Căn: NỔ HŨ", 9831_Info_3.png). The monsters killed, the clones and Erlang Shen's prize are the spins' own:
    // the line does not tell them.
    private static string? NgoKhongResult(bool freeSpins, short[] tiers)
    {
        var said = new List<string>();
        if (freeSpins)
        {
            said.Add("Vòng Quay Miễn Phí");
        }

        if (tiers.Length > 0)
        {
            said.Add("Lục Căn - nổ hũ GRAND");
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Sơn Tinh Thuỷ Tinh's three extras, in the words of its own rule pictures (ktek_slot_9999/Sprites/info4.png "lượt quay free",
    // info5.png "BONUS", and TutorialText9999b.json TEXT_WIN_JACKPOT "Nổ Hũ"): the free spins, the chests, and the one pool. The big
    // Wilds and the lines are the spins' own; the line does not tell them.
    private static string? SonTinhThuyTinhResult(bool picked, bool freeSpins, short[] tiers)
    {
        var said = new List<string>();
        if (freeSpins)
        {
            said.Add("Vòng quay miễn phí");
        }

        if (picked)
        {
            said.Add("Bonus mở rương");
        }

        if (tiers.Length > 0)
        {
            said.Add("Nổ hũ GRAND");
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // The Witcher's free game (Info_3.png: eight free spins) and its one jackpot, "Săn Tiền Thưởng" (Info_4.png). The twin swords,
    // the multiplier of the magic bar and Geralt's reel are the spins' own: the line does not tell them.
    private static string? WitcherResult(bool freeSpins, short[] tiers)
    {
        var said = new List<string>();
        if (freeSpins)
        {
            said.Add("Vòng miễn phí");
        }

        if (tiers.Length > 0)
        {
            said.Add("Săn Tiền Thưởng - nổ hũ GRAND");
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Ăn Khế Trả Vàng's free game "Đảo Vàng" (9998_Info_2.png: one of three birds, each its own spins and multiplier) and its mini game
    // "Chim Thần Nhả Ngọc" (9998_Info_1.png: twelve coins, three of a jackpot wins it). The multiplier, the spins and which coins came out
    // are the steps' own: the line does not tell them.
    private static string? AnKheTraVangResult(bool picked, int option, bool freeSpins, short[] tiers)
    {
        var said = new List<string>();
        if (freeSpins || option > 0)
        {
            said.Add(option switch
            {
                1 => "Đảo Vàng - chim trắng",
                2 => "Đảo Vàng - chim vàng",
                3 => "Đảo Vàng - chim đỏ",
                _ => "Đảo Vàng",
            });
        }

        if (picked)
        {
            said.Add(tiers.Length > 0
                ? "Chim Thần Nhả Ngọc - nổ hũ " + string.Join(", ", tiers.Select(tier => JackpotTiers.Name((JackpotTier)tier)))
                : "Chim Thần Nhả Ngọc");
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Cung Hỷ Phát Tài's free round, which the bonus bar's Gong opens ("10 lượt quay miễn phí", TutorialText9968.json
    // INTRO_GONG), and the four jackpots the wheel pops once that round is over - only the free round reaches them, because the
    // bar locks cells 2 and 4 to the jackpot and unlocks them there (UN_LOCK_JACKPOT). The credits the Gong collects, the
    // multiplier and the stacked Wilds are the spins' own: the line does not tell them.
    private static string? CungHyPhatTaiResult(bool freeSpins, short[] tiers)
    {
        var said = new List<string>();
        if (freeSpins)
        {
            said.Add("Vòng quay miễn phí");
        }

        said.AddRange(tiers.Select(tier => "Nổ hũ " + JackpotTiers.Name((JackpotTier)tier)));
        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Ngũ Long's free game with the spins it came to, and its two jackpots in the words of its rule page (Info_6.png: KIM TÀI for the
    // GRAND, five jackpot symbols; NGÂN LỘC for the MAJOR, four). The spins are counted, not the dragon named: a dragon grants 6 to 25
    // and a retrigger adds a NEW dragon's on top (TDATA session 3: 10 then 6), so one session holds two picks while the line reads one
    // argument - the count is what the player played either way. The ways, the wild's multiplier and the extra bet are the spins' own.
    private static string? NguLongResult(bool freeSpins, short[] tiers, int freeSteps)
    {
        var said = new List<string>();
        if (freeSpins)
        {
            said.Add("Vòng miễn phí - " + freeSteps.ToString(CultureInfo.InvariantCulture) + " lượt");
        }

        said.AddRange(tiers.Select(tier => (JackpotTier)tier == JackpotTier.Grand ? "Nổ hũ KIM TÀI" : "Nổ hũ NGÂN LỘC"));
        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Kho Báu Tứ Linh's two free games, which the player chooses between (page_4.png "FREE GAME", page_5.png "TOP UP"), and its
    // jackpots: the golden bowl a wild opens (page_0.png) and the one a round of free spins pops. The line says which free game was
    // played and how many spins it ran; the gems, the gold beasts bought and the pots opened are the spins' own.
    private static string? TuLinhResult(int option, bool freeSpins, short[] tiers, int freeSteps)
    {
        var said = new List<string>();
        if (freeSpins)
        {
            var name = option == 2 ? "TOP UP" : "FREE GAME";
            said.Add(name + " - " + freeSteps.ToString(CultureInfo.InvariantCulture) + " lượt");
        }

        said.AddRange(tiers.Select(tier => "Nổ hũ " + JackpotTiers.Name((JackpotTier)tier)));
        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Bí Mật Cleopatra's three things beyond its ways: the ten free spins the Scatters open (Info_Page3.png), the hold-and-respin
    // bonus the scarabs open (Info_Page4.png, played as mg steps, which is what `picked` counts) and the jackpot the wild pops on all
    // five reels of a free spin (infoPage2Right.csv). Its gamble is a session of its own and says so instead: the line's bet is then
    // what was staked, not what a spin cost.
    private static string? CleopatraResult(bool gamble, bool freeSpins, bool bonus, short[] tiers)
    {
        if (gamble)
        {
            return "Nhân đôi";
        }

        var said = new List<string>();
        if (freeSpins)
        {
            said.Add("Vòng miễn phí");
        }

        if (bonus)
        {
            said.Add("Vòng bonus");
        }

        if (tiers.Length > 0)
        {
            said.Add("Nổ hũ GRAND");
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Nhịp Điệu Sân Cỏ's free round (Info_4.png: seven free spins on two Scatters) and the jackpot its three Mascots pop when they
    // stand at the top together (Info_5.png). The Mascots' levels, the scatter bar and the sub wilds are the spins' own: the line does
    // not tell them.
    private static string? PitchRhythmResult(bool freeSpins, short[] tiers)
    {
        var said = new List<string>();
        if (freeSpins)
        {
            said.Add("Vòng miễn phí");
        }

        if (tiers.Length > 0)
        {
            said.Add("Nổ hũ GRAND");
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Thỏ Ngố's free round (9697_Info_3.png: six free spins on three Scatters, "Lượt quay miễn phí") and the jackpot its Lucky Box
    // pops when it fills (9697_Info_4.png). The gift boxes, the WILD columns and the mooncakes are the spins' own: the line does not
    // tell them.
    private static string? ThoNgoResult(bool freeSpins, short[] tiers)
    {
        var said = new List<string>();
        if (freeSpins)
        {
            said.Add("Lượt quay miễn phí");
        }

        if (tiers.Length > 0)
        {
            said.Add("Nổ hũ GRAND");
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Sắc Xuân Chợ Tết's free game (Info_2.png: ten free spins on three Scatters) and the GRAND its three jackpot symbols pop inside
    // that free game (Info_3.png). The two mascots' multipliers and the falls are the spins' own: the line does not tell them.
    private static string? SacXuanChoTetResult(bool freeSpins, short[] tiers)
    {
        var said = new List<string>();
        if (freeSpins)
        {
            said.Add("Vòng miễn phí");
        }

        if (tiers.Length > 0)
        {
            said.Add("Nổ hũ GRAND");
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Sư Tử Hộ Vệ's respins on the board that grows a row on every win (Info_8.png), its free round (Info_4.png: five Scatters or
    // more) and the GRAND the twentieth Scatter pours out (Info_6.png). How tall the board grew, the panel's multiplier and where the
    // badges lay are the spins' own: the line does not tell them.
    private static string? GuardianLionsResult(bool freeSpins, short[] tiers, int respins)
    {
        var said = new List<string>();
        if (respins > 0)
        {
            said.Add(string.Create(CultureInfo.InvariantCulture, $"{respins} lượt quay lại"));
        }

        if (freeSpins)
        {
            said.Add("Vòng miễn phí");
        }

        if (tiers.Length > 0)
        {
            said.Add("Nổ hũ GRAND");
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }

    // Linh Châu Ất Tỵ's free round, which its pearl lights ("Vòng Quay Miễn Phí", 9848_Info_2.png), and its one jackpot, won by three
    // money trees in a free spin (9848_Info_4.png). The pearl's level, its multipliers and the upgraded scroll are the steps' own: the
    // line does not tell them.
    private static string? LinhChauResult(bool freeSpins, short[] tiers)
    {
        var said = new List<string>();
        if (freeSpins)
        {
            said.Add("Vòng Quay Miễn Phí");
        }

        if (tiers.Length > 0)
        {
            said.Add("Cây Phát Tài - nổ hũ GRAND");
        }

        return said.Count == 0 ? null : string.Join(", ", said);
    }
    // Khủng Long has NO jackpot at all (docs/cong/go88/THIET-KE-SLOT-KHUNG-LONG.md §6), so the only thing a session opens beyond its
    // own cascade is the free round - five spins for every three Scatters (9809_Content_FreeSpins1.png). The board's size, the levels
    // its food reached and both bars are the steps' own: the line does not tell them.
    private static string? KhungLongResult(bool freeSpins) => freeSpins ? "Vòng miễn phí" : null;

    // Kho Báu Aztec has NO jackpot either (docs/cong/go88/THIET-KE-SLOT-AZTEC.md §6), so a session opens only its free round - ten
    // spins for four Scatters. Its buy button is extra level 2 (AztecGame.BuyExtraLevel) and a bought round is told apart, because
    // the line's bet is then fifty spins' worth and a reader must see why. The cascade, the tall boxes and the multiplier are the
    // steps' own: the line does not tell them.
    private static string? AztecResult(bool freeSpins, int extraLevel) => extraLevel == AztecGame.BuyExtraLevel
        ? "Mua vòng miễn phí"
        : freeSpins ? "Vòng miễn phí" : null;

    /// <summary>
    /// What a big slot's spin did beyond its lines, in the history's own words: its bonus round, the free spins it won - "×2" after them
    /// when their chain pays twice (Hải Tặc, HT16).
    /// </summary>
    public static string SlotExtras(bool bonus, short freeSpinsWon, int chainMultiplier = 1) =>
        (bonus ? ", vòng thưởng" : "")
        + (freeSpinsWon > 0 ? ", +" + freeSpinsWon.ToString(CultureInfo.InvariantCulture) + " lượt miễn phí" + Times(chainMultiplier) : "");

    /// <summary>
    /// What a Plinko spin came to, in the words of the board the player watched (<see cref="Board"/>: the multipliers of its bins, the
    /// client's <c>aBn</c>) - its balls by bin, the most paying first - then the lucky wheel its Spin Bonus bar earned, the mini game it
    /// opened and its jackpot. The mini game a won "Thử Vận May" opened drops no ball of its own, so its line says the mini game alone.
    /// </summary>
    public static string PlinkoResult(IReadOnlyList<short> steps, int? wheelBp, MiniGameVisit? mini, bool jackpot)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var words = new List<string>();
        if (steps.Count > 0)
        {
            words.Add(steps.Count.ToString(CultureInfo.InvariantCulture) + " bi: " + string.Join(
                ", ",
                steps.GroupBy(step => (int)step)
                    .OrderByDescending(bin => bin.Key)
                    .Select(bin => bin.Count().ToString(CultureInfo.InvariantCulture) + " ô " + PlinkoRate(Board.MultiplierOf(bin.Key)))));
        }

        if (wheelBp is { } bp)
        {
            words.Add("vòng quay " + (bp == LuckyWheel.BonusBp ? "BONUS" : PlinkoRate(bp / (decimal)PlinkoPayRates.Scale)));
        }

        if (mini is { } visit)
        {
            words.Add("mini game " + PlinkoLevels(visit.First) + (visit.Second is { } second ? " + " + PlinkoLevels(second) : ""));
        }

        if (jackpot)
        {
            words.Add("nổ hũ");
        }

        return string.Join(", ", words);
    }

    /// <summary>A mini game round in the history's words: how many levels its ladder came to.</summary>
    private static string PlinkoLevels(MiniGameRound round) => round.Levels.Count.ToString(CultureInfo.InvariantCulture) + " cấp";

    /// <summary>A multiplier as the board prints it, the client's own number (aBn): "0.2×", "1000×".</summary>
    private static string PlinkoRate(decimal multiplier) => multiplier.ToString("0.####", CultureInfo.InvariantCulture) + "×";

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
        507 => "RH",
        427 => "RL",
        506 => "AV",
        4156 or 4158 => "KN",
        _ => throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not a game with a shared jackpot."),
    };

    /// <summary>The gate a game's jackpot popped on, in the words its bets' lines use (docs/THIET-KE-HU.md §13).</summary>
    public static string JackpotGate(short gameId, short gate) => gameId switch
    {
        507 => RongHoGate(gate),
        427 => "số " + RouletteGate(gate),
        // Aviator pops on gate 0 alone: every bet of the round (V203, AviatorRoundStore.JackpotGate).
        506 when gate == 0 => "cả ván",
        // Keno pops on its tier: JP6 or JP8, the client's names (V243 writes the tier as the pop's gate).
        4156 when gate == 6 => "JP6",
        4158 when gate == 8 => "JP8",
        _ => throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not a game whose jackpot pops on a gate."),
    };

    /// <summary>
    /// Keno's twenty side gates in the rules image's words (docs/lich-su/HOP-DONG-KENO.md §8.2; Config3995.ts MAP_BET_BOX 1..20).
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

    /// <summary>
    /// A Rồng Hổ gate in words, by the version that played it: the two boards are NOT the same board. The Dual bundle (507) has
    /// seven gates, the Ktek bundle (2507) nineteen, and from gate 5 on even the seven they share are numbered differently — 5 is
    /// Hổ Đen at 507 and Rồng Đỏ at 2507. Reading one version's round with the other's words names the wrong gate, and a gate
    /// of 8 and up throws.
    /// </summary>
    public static string RongHoGate(short gameId, short gate) =>
        gameId == RongHoKtekVariant.GameId ? RongHoKtekGate(gate) : RongHoGate(gate);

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
    /// The Ktek bundle's nineteen gates (GameDefine3919.js:18-37 MAP_GATE_ID, whose keys are English: the words are ours, the
    /// family's for the three it shares and the suits as players say them — cơ, rô, tép, bích). The order is the bundle's, not
    /// the Dual bundle's: 4 and 5 are the Dragon's two colours, 6 and 7 the Tiger's.
    /// </summary>
    public static string RongHoKtekGate(short gate) => gate switch
    {
        1 => "Rồng",
        2 => "Hổ",
        3 => "Hòa",
        4 => "Rồng Đen",
        5 => "Rồng Đỏ",
        6 => "Hổ Đen",
        7 => "Hổ Đỏ",
        8 => "Rồng Tài",
        9 => "Rồng Xỉu",
        10 => "Hổ Tài",
        11 => "Hổ Xỉu",
        12 => "Rồng Cơ",
        13 => "Hổ Cơ",
        14 => "Rồng Rô",
        15 => "Hổ Rô",
        16 => "Rồng Tép",
        17 => "Hổ Tép",
        18 => "Rồng Bích",
        19 => "Hổ Bích",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Rồng Hổ Ktek gate is 1 to 19."),
    };

    /// <summary>
    /// Config3971.ts BET_IDS 1..5: Player, Banker, Tie, Player pair, Banker pair — in the words the client's own chat uses for
    /// them (Config3971.ts:77 CHAT_SUGGEST: "Con", "Cái", "Hoà", "Đôi"); the client names no gate in its history popup (it
    /// draws them, PopupHistory3971.ts:407).
    /// <para>
    /// 🔴 EVERY version of the family, with no branch on game_id: game.baccarat_round holds the FAMILY's numbering. Baccarat
    /// Classic 2420 numbers its own five gates differently on the wire (1 con đôi, 2 con, 3 hoà, 4 cái, 5 cái đôi,
    /// BaccaratClassicGates), and its session turns a wire gate into the family's before the bet is ever written — so a row read back
    /// here means the same gate whichever version laid it, and the words are the ones that version's client uses too.
    /// </para>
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
