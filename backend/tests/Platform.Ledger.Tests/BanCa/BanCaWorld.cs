using System.Security.Cryptography;
using Games.BanCa;
using Games.BanCa.ThiemThu;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Games.BanCa;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// One database with Bắn Cá's session store over it, connected as the RUNTIME role like the hosts, its switch (closed by
/// V340) opened by the toggle alone (<see cref="SwitchToggle"/>: migration tests seed with this world). Players are real rows
/// (<see cref="TaiXiuWorld.PlayerAsync"/>); desks are the store's own.
/// </summary>
internal sealed class BanCaWorld
{
    /// <summary>The normal room's smallest bullet (Q2).</summary>
    public const long LeastBet = 100;

    public static readonly TimeSpan Held = TimeSpan.FromMinutes(1);

    private BanCaWorld(TestDatabase db)
    {
        Db = db;
        Players = new TaiXiuWorld(db);
        Store = StoreOf(db);
    }

    public TestDatabase Db { get; }

    public TaiXiuWorld Players { get; }

    public BanCaSessionStore Store { get; }

    /// <summary>A second store over the same database, as another host's: its test seams are its own.</summary>
    public BanCaSessionStore AnotherStore() => StoreOf(Db);

    public static async Task<BanCaWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        await SwitchToggle.SetAsync(db, BanCaThiemThuRules.GameId, open: true, "the tests", "open for the tests", cancellationToken);
        return new BanCaWorld(db);
    }

    private static BanCaSessionStore StoreOf(TestDatabase db) => new(
        db.App,
        db.Ledger,
        BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId),
        TimeProvider.System,
        NullLogger<BanCaSessionStore>.Instance);

    public Task<BanCaDeskRow> DeskAsync(CancellationToken cancellationToken) => DeskAsync(RoomKind.Normal, cancellationToken);

    /// <summary>A desk of <paramref name="room"/>: rooms 3 and 4 seed their jackpot first.</summary>
    public Task<BanCaDeskRow> DeskAsync(RoomKind room, CancellationToken cancellationToken) =>
        Store.OpenDeskAsync(BanCaThiemThuRules.GameId, room, seed: 1_993, preRoll: TimeSpan.FromSeconds(30), cancellationToken);

    /// <summary>What the room's jackpot holds (0: never seeded).</summary>
    public async Task<long> JackpotAsync(RoomKind room, CancellationToken cancellationToken) =>
        await Db.Ledger.FindBalanceAsync(AccountKind.JackpotReal, BanCaGame.JackpotOwnerOf(BanCaThiemThuRules.GameId, room), cancellationToken) ?? 0;

    /// <summary>What a seat asks for: the normal room's smallest bullet, a fresh ticket, held a minute.</summary>
    public static BanCaOpenRequest Request(TestPlayer player, long deskId, short seat) =>
        new(player.Id, player.LoginId, deskId, seat, LeastBet, RandomNumberGenerator.GetBytes(32), Held);

    /// <summary>A new player with <paramref name="funds"/>, sat at <paramref name="seat"/> of the desk.</summary>
    public async Task<(TestPlayer Player, BanCaOpened Session)> OpenAsync(long funds, long deskId, short seat, CancellationToken cancellationToken)
    {
        var player = await Players.PlayerAsync(funds, cancellationToken);
        var open = await Store.OpenAsync(Request(player, deskId, seat), cancellationToken);
        return (player, open.Session ?? throw new InvalidOperationException($"The session did not open: {open.Refusal}."));
    }

    /// <summary>A batch the store must write: its result, never a refusal.</summary>
    public async Task<BanCaWritten> WriteAsync(BanCaBatch batch, CancellationToken cancellationToken)
    {
        var write = await Store.WriteAsync(batch, cancellationToken);
        return write.Written ?? throw new InvalidOperationException($"Batch {batch.Seq} of session {batch.SessionId} was refused: {write.Failure}.");
    }

    /// <summary>Coins into the player's main account, from the issuance, as a deposit would.</summary>
    public async Task FundAsync(TestPlayer player, long amount, CancellationToken cancellationToken)
    {
        var issuance = await Db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, cancellationToken);
        await Db.Ledger.PostAsync(Commands.Issue($"issue:banca:{player.Id}:{Guid.NewGuid():N}", issuance, player.Main, amount), cancellationToken);
    }

    public Task<long> MainAsync(TestPlayer player, CancellationToken cancellationToken) => Db.Ledger.GetBalanceAsync(player.Main, cancellationToken);

    public async Task<long> EscrowAsync(long sessionId, CancellationToken cancellationToken) =>
        await Db.Ledger.FindBalanceAsync(AccountKind.BanCaSessionEscrow, sessionId, cancellationToken) ?? throw new InvalidOperationException("No escrow.");

    public async Task<long> HouseAsync(CancellationToken cancellationToken) =>
        await Db.Ledger.FindBalanceAsync(AccountKind.HouseCapital, null, cancellationToken) ?? 0;

    /// <summary>The ledger transactions of a session: its buy-in, its batches that moved money, its top-ups, its close.</summary>
    public Task<long> TransactionsAsync(long sessionId) =>
        Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.BanCaSession} AND reference_id = {sessionId}");

    public async Task<T> SessionAsync<T>(long sessionId, string column)
    {
        await using var command = Db.Admin.CreateCommand($"SELECT {column} FROM game.banca_session WHERE id = $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = sessionId });
        return (T)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>A bullet as its row says: "outcome:resolved_seq", or "flying".</summary>
    public Task<string> BulletAsync(long sessionId, long bulletId) =>
        Db.ScalarAsync<string>(
            $"SELECT coalesce(outcome::text || ':' || resolved_seq::text, 'flying') FROM game.banca_bullet WHERE session_id = {sessionId} AND bullet_id = {bulletId}");

    /// <summary>A statement as the RUNTIME role, as a host would send it.</summary>
    public async Task ExecuteAsAppAsync(string sql)
    {
        await using var command = Db.App.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }

    public static BanCaBatch Batch(BanCaOpened session, BanCaDeskRow desk, int seq, BanCaShot[]? shots = null, BanCaHit[]? hits = null, long[]? refunds = null) =>
        new(session.SessionId, desk.Id, seq, shots ?? [], hits ?? [], refunds ?? []);
}
