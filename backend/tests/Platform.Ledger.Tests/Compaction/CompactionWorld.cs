using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Sicbo;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;
using TaiXiuDice = Games.TaiXiu.Dice;
using TaiXiuSide = Games.TaiXiu.Side;
using SicboDice = Games.Sicbo.Dice;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// The three games played through their real stores, as the RUNTIME role — what a compaction finds on production — then
/// moved back in time as the OWNER (<see cref="AgeAsync"/>): the database's clock cannot be wound, and 30 days cannot be
/// waited for. Only rounds and the ledger move; logins, leases, tables and hosts stay in the present, so the stores still
/// take a request sent again.
/// </summary>
internal sealed class CompactionWorld
{
    /// <summary>Tài Xỉu: Tài 5,000 against Xỉu 3,000, Tài wins (13): Tài gets back 2,000 by balancing and is paid 5,940 (rake 60).</summary>
    public static readonly TaiXiuDice Thirteen = new(2, 5, 6);

    /// <summary>Sicbo: a nine — Xỉu (gate 4) wins 1:1, Tài (gate 3) loses.</summary>
    public static readonly SicboDice Nine = new(2, 2, 5);

    public const int SicboTai = 3;
    public const int SicboXiu = 4;

    private CompactionWorld(TestDatabase db, TaiXiuWorld taiXiu, SicboWorld sicbo, CardTableWorld cards)
    {
        Db = db;
        TaiXiu = taiXiu;
        Sicbo = sicbo;
        Cards = cards;
    }

    public TestDatabase Db { get; }

    public TaiXiuWorld TaiXiu { get; }

    public SicboWorld Sicbo { get; }

    public CardTableWorld Cards { get; }

    public TaiXiuLease TaiXiuLease { get; private set; } = null!;

    public SicboLease SicboLease { get; private set; } = null!;

    public TestPlayer Tai { get; private set; } = null!;

    public TestPlayer Xiu { get; private set; } = null!;

    /// <summary>Tài Xỉu: settled (Tài won), voided (Xỉu's 1,000 refunded), and the newest, settled.</summary>
    public long TaiXiuSettled { get; private set; }

    public long TaiXiuVoided { get; private set; }

    public long TaiXiuNewest { get; private set; }

    /// <summary>The batch of the settled round's bets, as the host sent it: what is sent again.</summary>
    public BetBatch TaiXiuSettledBets { get; private set; } = null!;

    public TestPlayer SicboWinner { get; private set; } = null!;

    public TestPlayer SicboLoser { get; private set; } = null!;

    /// <summary>Sicbo: settled (the winner 10,000 on Xỉu, the loser 5,000 on Tài), voided (the loser's 1,000), the newest.</summary>
    public long SicboSettled { get; private set; }

    public long SicboVoided { get; private set; }

    public long SicboNewest { get; private set; }

    public SicboBetBatch SicboSettledBets { get; private set; } = null!;

    public TestPlayer[] CardPlayers { get; private set; } = [];

    /// <summary>Cards: two settled (players 0 and 1 — +7,000 / −7,000, then 2 and 3), one voided (4, 5), one playing (0, 1).</summary>
    public long CardSettled { get; private set; }

    public long CardSettledAgain { get; private set; }

    public long CardVoided { get; private set; }

    public long CardPlaying { get; private set; }

    public long CardSettledTable { get; private set; }

    /// <summary>The table of the second settled round: no round of it plays any more — where its hold is sent again.</summary>
    public long CardSettledAgainTable { get; private set; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Every game played; the first card round's rake collected, the second's left pending.</summary>
    public static async Task<CompactionWorld> PlayAsync(TestDatabase db)
    {
        var world = new CompactionWorld(db, new TaiXiuWorld(db), await SicboWorld.CreateAsync(db, Ct), await CardTableWorld.CreateAsync(db));
        await world.PlayTaiXiuAsync();
        await world.PlaySicboAsync();
        await world.PlayCardsAsync();
        return world;
    }

    private async Task PlayTaiXiuAsync()
    {
        TaiXiuLease = await TaiXiu.LeaseAsync(cancellationToken: Ct);
        Tai = await TaiXiu.PlayerAsync(100_000, Ct);
        Xiu = await TaiXiu.PlayerAsync(100_000, Ct);

        var settled = await TaiXiu.OpenAsync(TaiXiuLease, Ct);
        TaiXiuSettledBets = TaiXiuWorld.Batch(settled.Id, TaiXiuWorld.Bet(Tai, TaiXiuSide.Tai, 5_000), TaiXiuWorld.Bet(Xiu, TaiXiuSide.Xiu, 3_000));
        await TaiXiu.Store.PostBetBatchAsync(TaiXiuSettledBets, Ct);
        await TaiXiu.MakeDueAsync(settled.Id, Ct);
        Assert.True(await TaiXiu.Store.CloseAsync(TaiXiuLease, settled.Id, Thirteen, Ct));
        Assert.True(await TaiXiu.Store.SettleAsync(TaiXiuLease, settled.Id, Ct));
        TaiXiuSettled = settled.Id;

        var voided = await TaiXiu.OpenAsync(TaiXiuLease, Ct);
        await TaiXiu.Store.PostBetBatchAsync(TaiXiuWorld.Batch(voided.Id, TaiXiuWorld.Bet(Xiu, TaiXiuSide.Xiu, 1_000)), Ct);
        Assert.True(await TaiXiu.Store.FreezeForVoidAsync(TaiXiuLease, voided.Id, Ct));
        Assert.True(await TaiXiu.Store.VoidAsync(TaiXiuLease, voided.Id, Ct));
        TaiXiuVoided = voided.Id;

        var newest = await TaiXiu.OpenAsync(TaiXiuLease, Ct);
        await TaiXiu.Store.PostBetBatchAsync(TaiXiuWorld.Batch(newest.Id, TaiXiuWorld.Bet(Tai, TaiXiuSide.Tai, 2_000), TaiXiuWorld.Bet(Xiu, TaiXiuSide.Xiu, 2_000)), Ct);
        await TaiXiu.MakeDueAsync(newest.Id, Ct);
        Assert.True(await TaiXiu.Store.CloseAsync(TaiXiuLease, newest.Id, Thirteen, Ct));
        Assert.True(await TaiXiu.Store.SettleAsync(TaiXiuLease, newest.Id, Ct));
        TaiXiuNewest = newest.Id;
    }

    private async Task PlaySicboAsync()
    {
        SicboLease = await Sicbo.LeaseAsync(cancellationToken: Ct);
        SicboWinner = await Sicbo.Players.PlayerAsync(100_000, Ct);
        SicboLoser = await Sicbo.Players.PlayerAsync(100_000, Ct);

        var settled = await Sicbo.BettingAsync(SicboLease, SicboWorld.Draw(Nine), Ct);
        SicboSettledBets = SicboWorld.Batch(settled.Id, SicboWorld.Request(SicboWinner, 1, (SicboXiu, 10_000)), SicboWorld.Request(SicboLoser, 1, (SicboTai, 5_000)));
        await Sicbo.Store.PostBetBatchAsync(SicboSettledBets, Games.Sicbo.GateLimits.Measured, Ct);
        await EndSicboAsync(settled.Id);
        SicboSettled = settled.Id;

        var voided = await Sicbo.BettingAsync(SicboLease, SicboWorld.Draw(Nine), Ct);
        await Sicbo.BetAsync(voided.Id, Ct, SicboWorld.Request(SicboLoser, 1, (SicboTai, 1_000)));
        Assert.True(await Sicbo.Store.FreezeForVoidAsync(SicboLease, voided.Id, Ct));
        Assert.True(await Sicbo.Store.VoidAsync(SicboLease, voided.Id, Ct));
        SicboVoided = voided.Id;

        var newest = await Sicbo.BettingAsync(SicboLease, SicboWorld.Draw(Nine), Ct);
        await Sicbo.BetAsync(newest.Id, Ct, SicboWorld.Request(SicboWinner, 1, (SicboXiu, 2_000)));
        await EndSicboAsync(newest.Id);
        SicboNewest = newest.Id;
    }

    private async Task EndSicboAsync(long roundId)
    {
        await Sicbo.ShiftAsync(roundId, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await Sicbo.Store.CloseAsync(SicboLease, roundId, Ct));
        await Sicbo.ShiftAsync(roundId, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await Sicbo.Store.SettleAsync(SicboLease, roundId, Ct));
    }

    private async Task PlayCardsAsync()
    {
        CardPlayers = new TestPlayer[6];
        for (var i = 0; i < CardPlayers.Length; i++)
        {
            CardPlayers[i] = await Cards.PlayerAsync();
        }

        (CardSettledTable, CardSettled) = await Cards.HeldAsync(CardPlayers[0], CardPlayers[1]);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await Cards.Store.SettleAsync(Cards.SettlementOf(CardSettled, 7_000, 7_000, -7_000), Ct));
        Assert.IsType<MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Applied>(await Cards.Store.CollectPendingRakeAsync(Ct));

        (CardSettledAgainTable, CardSettledAgain) = await Cards.HeldAsync(CardPlayers[2], CardPlayers[3]);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await Cards.Store.SettleAsync(Cards.SettlementOf(CardSettledAgain, 9_000, -9_000, 9_000), Ct));

        (_, CardVoided) = await Cards.HeldAsync(CardPlayers[4], CardPlayers[5]);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await Cards.Store.VoidAsync(CardVoided, VoidReason.Stop, CardTableWorld.Refunded, Ct));

        // The playing round is the newest card round: it sits at the settled round's table, which stays open.
        var playing = await Cards.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(
            await Cards.Store.HoldAsync(Cards.HoldOf(playing, CardSettledTable, CardPlayers[0], CardPlayers[1]), Ct));
        CardPlaying = playing;
    }

    /// <summary>
    /// Moves every round, every round's rows and the whole ledger <paramref name="back"/> in time, as the OWNER with the
    /// triggers off — every instant of a row at once, so each CHECK between them still holds.
    /// </summary>
    public async Task AgeAsync(TimeSpan back)
    {
        string[] tables =
        [
            "game.round", "game.round_player", "game.bet",
            "game.sicbo_round", "game.sicbo_round_player", "game.sicbo_bet",
            "game.baucua_round", "game.baucua_round_player", "game.baucua_bet",
            "game.xocdia_round", "game.xocdia_round_player", "game.xocdia_bet",
            "game.rongho_round", "game.rongho_round_player", "game.rongho_bet",
            "game.lode_draw", "game.lode_ticket",
            "game.baccarat_round", "game.baccarat_round_player", "game.baccarat_bet",
            "game.slot_spin", "game.slot_gamble", "game.slot_gamble_step",
            "game.trenduoi_session", "game.trenduoi_step",
            "game.roulette_round", "game.roulette_round_player", "game.roulette_bet", "game.roulette_cancel",
            "game.aviator_round", "game.aviator_bet",
            "game.sunrong_round", "game.sunrong_round_player", "game.sunrong_bet",
            "game.qilin_round", "game.qilin_round_player", "game.qilin_bet",
            "game.xeng_round", "game.xeng_round_player", "game.xeng_bet",
            "game.blackjack_round", "game.blackjack_round_player",
            "game.keno_round", "game.keno_round_player", "game.keno_bet", "game.keno_ticket",
            "game.xidach_round", "game.xidach_round_player", "game.xidach_bet", "game.xidach_move",
            "game.cc30_slot_session", "game.cc30_slot_step", "game.cc30_slot_force",
            "game.chan_round",
            "game.coup_round", "game.coup_move",
            // A bullet has no instant of its own: its batch's written_at says when it flew.
            "game.banca_session", "game.banca_batch", "game.banca_kill",
            // The live games: our rounds and the Dealer's rounds they were opened on (the feed's mirror stays).
            "game.live_round", "game.live_bet_round", "game.live_bet_player", "game.live_bet",
            "game.card_round", "game.card_hold_answer",
            "ledger.transaction", "ledger.entry",
        ];
        await using var connection = await Db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        foreach (var table in tables)
        {
            var columns = new List<string>();
            await using (var read = new NpgsqlCommand(
                """
                SELECT column_name FROM information_schema.columns
                 WHERE table_schema || '.' || table_name = $1 AND data_type = 'timestamp with time zone'
                 ORDER BY ordinal_position
                """,
                connection,
                transaction))
            {
                read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = table });
                await using var reader = await read.ExecuteReaderAsync(Ct);
                while (await reader.ReadAsync(Ct))
                {
                    columns.Add(reader.GetString(0));
                }
            }

            Assert.NotEmpty(columns);
            var set = string.Join(", ", columns.Select(c => $"{c} = {c} - $1 * interval '1 second'"));
            await using var update = new NpgsqlCommand($"UPDATE {table} SET {set}", connection, transaction);
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalSeconds });
            await update.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    public static BusinessCalendar Calendar { get; } = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    public LedgerReconciler Reconciler() =>
        // A threshold no test reaches: no relay runs here, and the outbox fills with the rounds' balance changes.
        new(Db.App, new OutboxMonitor(Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance);

    public LedgerCompactor Compactor(CompactionOptions? options = null) =>
        new(Db.App, Reconciler(), Calendar, Options.Create(options ?? new CompactionOptions { PauseBetweenBatches = TimeSpan.Zero }),
            NullLogger<LedgerCompactor>.Instance);

    /// <summary>Every account's balance — but the rounds' escrows, which a compaction deletes (they are 0).</summary>
    public async Task<Dictionary<long, long>> BalancesAsync()
    {
        var balances = new Dictionary<long, long>();
        await using var command = Db.Admin.CreateCommand(
            $"SELECT id, balance FROM ledger.account WHERE kind NOT IN ({(short)AccountKind.BlackjackRoundEscrow}, {(short)AccountKind.SlotGambleEscrow}, {(short)AccountKind.RoundEscrow}, {(short)AccountKind.SicboRoundEscrow}, {(short)AccountKind.BauCuaRoundEscrow}, {(short)AccountKind.XocDiaRoundEscrow}, {(short)AccountKind.RongHoRoundEscrow}, {(short)AccountKind.LoDeDrawEscrow}, {(short)AccountKind.BaccaratRoundEscrow}, {(short)AccountKind.TrenDuoiSessionEscrow}, {(short)AccountKind.RouletteRoundEscrow}, {(short)AccountKind.AviatorRoundEscrow}, {(short)AccountKind.KenoRoundEscrow}, {(short)AccountKind.XengRoundEscrow}, {(short)AccountKind.SunRongRoundEscrow}, {(short)AccountKind.QilinRoundEscrow}, {(short)AccountKind.XiDachRoundEscrow}, {(short)AccountKind.ChanRoundEscrow}, {(short)AccountKind.CoUpRoundEscrow}, {(short)AccountKind.BanCaSessionEscrow}, {(short)AccountKind.LiveRoundEscrow}) ORDER BY id");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            balances[reader.GetInt64(0)] = reader.GetInt64(1);
        }

        return balances;
    }

    /// <summary>Every player's whole history per game, as report.player_lifetime reads it — one line per player and game.</summary>
    public async Task<List<string>> LifetimesAsync()
    {
        var lines = new List<string>();
        await using var command = Db.App.CreateCommand(
            """
            SELECT p.id, l.game_id, l.rounds, l.voided_rounds, l.staked, l.voided, l.refunded, l.won, l.lost, l.rake, l.table_stake
              FROM identity.player AS p
             CROSS JOIN LATERAL report.player_lifetime(p.id) AS l
             ORDER BY p.id, l.game_id
            """);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            lines.Add(string.Join(' ', Enumerable.Range(0, reader.FieldCount).Select(i => Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture))));
        }

        return lines;
    }

    /// <summary>The ids of the rounds of each table that are still there.</summary>
    public async Task<string> RoundsLeftAsync() =>
        await Db.ScalarAsync<string>(
            """
            SELECT concat_ws(' | ',
                   'taixiu ' || coalesce((SELECT string_agg(id::text, ',' ORDER BY id) FROM game.round), ''),
                   'sicbo ' || coalesce((SELECT string_agg(id::text, ',' ORDER BY id) FROM game.sicbo_round), ''),
                   'cards ' || coalesce((SELECT string_agg(id::text, ',' ORDER BY id) FROM game.card_round), ''))
            """);

    public string RoundsExpectedAfterCompaction() =>
        string.Create(CultureInfo.InvariantCulture, $"taixiu {TaiXiuNewest} | sicbo {SicboNewest} | cards {CardPlaying}");

    public Task<long> TransactionsAsync() => Db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction");

    /// <summary>
    /// Every account ever written, with its balance and how many entries it has had — the escrows too, which <see cref="BalancesAsync"/>
    /// leaves out. An account opened and never written is not in it: the escrow a request sent again after its round was compacted opens
    /// before its transaction is refused, which the reconciliation tells.
    /// </summary>
    public Task<string> WrittenAccountsAsync() => Db.ScalarAsync<string>(
        "SELECT coalesce(string_agg(id::text || ':' || balance::text || ':' || entry_seq::text, ' ' ORDER BY id), '') FROM ledger.account WHERE balance <> 0 OR entry_seq <> 0");

    /// <summary>Runs SQL as the OWNER with the triggers off: a state no role of the platform can make.</summary>
    public async Task AsOwnerAsync(string sql)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>The books' violations of a reconciliation (the checks of the running of the games set aside).</summary>
    public static List<string> BooksViolations(ReconciliationReport report) =>
        [.. report.Violations.Where(v => !ReconciliationChecks.IsOperational(v.Check)).Select(v => $"{v.Check} {v.Subject}: {v.Detail}")];
}
