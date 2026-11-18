using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.LanSinh;
using Games.Slots.NaTra;
using Games.Slots.TayDu;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Slots;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// One database with the cc30 slot family's session store over it, connected as the RUNTIME role like the hosts; players are
/// real rows; the version's switch (Na Tra's unless said, closed by V280; Ông Đồ's by V283) is opened. A paid spin's outcome is set
/// the way an operator sets it (<see cref="OrderAsync"/>), so a test goes through the whole transaction with the feature it wants.
/// </summary>
internal sealed class Cc30SlotWorld
{
    private Cc30SlotWorld(TestDatabase db, IRandomSource random, short gameId)
    {
        Db = db;
        GameId = gameId;
        Store = new Cc30SlotSessionStore(
            db.App,
            db.Ledger,
            TimeProvider.System,
            BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId),
            random,
            SlotWorld.SignUpClosed,
            NullLogger<Cc30SlotSessionStore>.Instance);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    /// <summary>The version the world plays.</summary>
    public short GameId { get; }

    public Cc30SlotSessionStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    public static async Task<Cc30SlotWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken, IRandomSource? random = null, short gameId = NaTraGame.Gid)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(gameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new Cc30SlotWorld(db, random ?? new CryptoRandomSource(), gameId);
    }

    /// <summary>A client command id, in the shape the client makes them.</summary>
    public static string NewCommandId() => "9929---" + Guid.NewGuid().ToString("D");

    public async Task<Cc30SpinOrder> SpinOrderAsync(TestPlayer player, string betId, CancellationToken cancellationToken) =>
        new(await Store.NextSessionIdAsync(cancellationToken), Guid.NewGuid(), GameId, player.Id, player.LoginId, betId, NewCommandId());

    /// <summary>A paid spin that must be played.</summary>
    public async Task<Cc30SlotPlayed> SpinAsync(TestPlayer player, string betId, CancellationToken cancellationToken)
    {
        var result = await Store.SpinAsync(await SpinOrderAsync(player, betId, cancellationToken), cancellationToken);
        return result.Played ?? throw new Xunit.Sdk.XunitException($"The paid spin was refused: {result.Refusal}.");
    }

    public Task<Cc30SlotResult> StepAsync(TestPlayer player, PlayCommand command, int argument, CancellationToken cancellationToken, string? commandId = null) =>
        Store.AdvanceAsync(new Cc30StepOrder(GameId, player.Id, commandId ?? NewCommandId(), command, argument), cancellationToken);

    /// <summary>Every later step of the player's open session, to its end: the option given, the first closed cell of a pick.</summary>
    public async Task<List<Cc30SlotPlayed>> PlayOutAsync(TestPlayer player, int option, CancellationToken cancellationToken)
    {
        var steps = new List<Cc30SlotPlayed>();
        while (await Store.OpenSessionOfAsync(player.Id, GameId, cancellationToken) is { } open)
        {
            var result = await StepAsync(player, open.Next, ArgumentFor(open, option), cancellationToken);
            steps.Add(result.Played ?? throw new Xunit.Sdk.XunitException($"Step {open.Version + 1} was refused: {result.Refusal}."));
            Assert.True(steps.Count < 500, "A session ends.");
        }

        return steps;
    }

    /// <summary>The argument of the command an open session waits for: the option given, the first closed cell of a pick.</summary>
    public static int ArgumentOf(Cc30OpenSession open, int option) => open.Next switch
    {
        PlayCommand.FreeSpinOption => option,
        PlayCommand.MiniGame => NaTraGame.Read(open.State).Pick!.Cells.Select((value, cell) => (value, cell)).First(entry => entry.value == 0).cell,
        _ => 0,
    };

    /// <summary>
    /// The argument of the command an open session of this world's version waits for: Lân Sinh's first closed envelope of a pick; Tây Du's
    /// first closed peach, as its cOp (the cell plus one).
    /// </summary>
    public int ArgumentFor(Cc30OpenSession open, int option) => (GameId, open.Next) switch
    {
        (LanSinhGame.Gid, PlayCommand.MiniGame) => LanSinhGame.Read(open.State).Envelopes!.Closed[0],
        (TayDuGame.Gid, PlayCommand.MiniGame) => Enumerable.Range(0, PeachBanquet.CellCount).First(cell => !TayDuGame.Read(open.State).Peaches!.Opened.Contains(cell)) + 1,
        _ => ArgumentOf(open, option),
    };

    /// <summary>An operator's order for the player's next paid spin of the version.</summary>
    public async Task OrderAsync(TestPlayer player, short kind, JackpotTier? tier)
    {
        await using var command = Db.Admin.CreateCommand(
            $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES ({GameId}, {player.Id}, {kind}, {(tier is { } t ? ((short)t).ToString(System.Globalization.CultureInfo.InvariantCulture) : "NULL")}, 'the tests')");
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    public async Task AutoLoseAsync(int bp)
    {
        await using var command = Db.Admin.CreateCommand(
            $"INSERT INTO game.cc30_slot_lever (game_id, auto_lose_bp, changed_by) VALUES ({GameId}, {bp}, 'the tests') ON CONFLICT (game_id) DO UPDATE SET auto_lose_bp = EXCLUDED.auto_lose_bp");
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken) => Db.Ledger.GetBalanceAsync(account, cancellationToken);

    public async Task<long> HouseAsync(CancellationToken cancellationToken) =>
        await Db.Ledger.FindBalanceAsync(AccountKind.HouseCapital, null, cancellationToken) ?? 0;

    /// <summary>What a pool of the version holds now; zero before its first spin.</summary>
    public async Task<long> PoolAsync(int betLevel, JackpotTier tier, CancellationToken cancellationToken)
    {
        var id = await Db.ScalarAsync<long>($"SELECT id FROM game.cc30_slot_pool WHERE game_id = {GameId} AND bet_level = {betLevel} AND tier = {(short)tier}");
        return await Db.Ledger.FindBalanceAsync(AccountKind.Cc30SlotJackpot, id, cancellationToken) ?? 0;
    }

    /// <summary>A session's ledger transactions.</summary>
    public Task<long> TransactionsAsync(long sessionId) => Db.ScalarAsync<long>(
        $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.Cc30SlotSession} AND reference_id = {sessionId}");

    /// <summary>Every transaction of the family's sessions sums to zero, entry by entry, and returns how many there are.</summary>
    public async Task<long> AssertBooksBalanceAsync()
    {
        var unbalanced = await Db.ScalarAsync<long>(
            $"""
            SELECT count(*) FROM (SELECT t.id FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id
                                   WHERE t.reference_kind = {LedgerReferenceKind.Cc30SlotSession} GROUP BY t.id HAVING sum(e.amount) <> 0) AS x
            """);
        Assert.Equal(0, unbalanced);
        return await Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.Cc30SlotSession}");
    }

    /// <summary>The steps of a session as the database holds them: their versions, ascending.</summary>
    public async Task<int[]> VersionsAsync(long sessionId)
    {
        var versions = await Db.ScalarAsync<string>($"SELECT coalesce(string_agg(version::text, ',' ORDER BY version), '') FROM game.cc30_slot_step WHERE session_id = {sessionId}");
        return versions.Length == 0 ? [] : [.. versions.Split(',').Select(int.Parse)];
    }
}
