using System.Globalization;
using System.Text.RegularExpressions;
using Games.Slots.BiNgo;
using Games.Slots.Cc30;
using Games.Slots.Frankenstein;
using Games.Slots.LocMaNhuY;
using Games.Slots.Momotaro;
using Games.Slots.LanSinh;
using Games.Slots.NaTra;
using Games.Slots.OngDo;
using Games.Slots.Santa;
using Games.Slots.TayDu;
using Games.Slots.TuThanThu;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// The family's lines in the profile's play history (HistoryRounds.Cc30SlotsAsync; docs/THIET-KE-SLOT-CC30.md Q13): one a finished
/// session, its code NT and its number, its bet, what it opened in Na Tra's words — Thiên Kiếp, Đại Chiến, Luyện Công, a fire popped —
/// and what the whole session moved; a session still open has no line yet.
/// </summary>
public sealed class Cc30SlotHistoryTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_finished_session_is_one_line_in_na_tras_words_and_an_open_one_none_yet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var player = await game.Players.PlayerAsync(Funds, Ct);

        await game.OrderAsync(player, NaTraOrders.Nothing, null);
        var lost = await game.SpinAsync(player, "55", Ct);
        await game.OrderAsync(player, NaTraOrders.JackpotPick, JackpotTier.Mini);
        var picked = await game.SpinAsync(player, "35", Ct);
        await game.PlayOutAsync(player, 0, Ct);
        await game.OrderAsync(player, NaTraOrders.FreeOption, null);
        var fought = await game.SpinAsync(player, "55", Ct);
        await game.PlayOutAsync(player, 1, Ct);
        await game.OrderAsync(player, NaTraOrders.FreeOption, null);
        var trained = await game.SpinAsync(player, "55", Ct);
        await game.PlayOutAsync(player, 2, Ct);
        await game.OrderAsync(player, NaTraOrders.FreeOption, null);
        var open = await game.SpinAsync(player, "55", Ct);
        Assert.False(open.Finished);

        var lines = (await history.ReadPageAsync(player.Id, 0, 50, Ct)).ToList();
        Assert.All(lines, line => Assert.Equal("Na Tra", line.Service));
        Assert.DoesNotContain(lines, line => line.Description.StartsWith(Code(open.SessionId), StringComparison.Ordinal));
        Assert.Equal((Code(lost.SessionId) + " - Cược 220,000, Thua 220,000", -220_000L), Single(lines, lost.SessionId));

        var (pick, pickNet) = Single(lines, picked.SessionId);
        Assert.Equal(Code(picked.SessionId) + " - Cược 22,000, Kết quả : Thiên Kiếp, nổ hũ Xích Hỏa, Thắng " + Money(pickNet), pick);

        // A free game pops a fire seldom, but may: the line then says which.
        var (fight, fightNet) = Single(lines, fought.SessionId);
        Assert.Matches(new Regex("^" + Regex.Escape(Code(fought.SessionId) + " - Cược 220,000, Kết quả : Đại Chiến") + "(, nổ hũ [^,]+(, [^,]+)*)?, (Thắng|Thua) " + Regex.Escape(Money(Math.Abs(fightNet))) + "$"), fight);
        var (train, trainNet) = Single(lines, trained.SessionId);
        Assert.Matches(new Regex("^" + Regex.Escape(Code(trained.SessionId) + " - Cược 220,000, Kết quả : Luyện Công") + "(, nổ hũ [^,]+(, [^,]+)*)?, (Thắng|Thua) " + Regex.Escape(Money(Math.Abs(trainNet))) + "$"), train);
    }

    [Fact]
    public async Task A_finished_ong_do_session_is_one_line_in_its_words()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: OngDoGame.Gid);
        var history = new GameHistory(db.App);
        var player = await game.Players.PlayerAsync(Funds, Ct);

        await game.OrderAsync(player, OngDoOrders.Nothing, null);
        var lost = await game.SpinAsync(player, "20", Ct);

        // An operator's free game with Hũ Lộc: within two spins of "10" (the first may only send the gold in).
        await game.OrderAsync(player, OngDoOrders.FreeGame, JackpotTier.Major);
        var opened = await game.SpinAsync(player, "10", Ct);
        if (opened.Finished)
        {
            opened = await game.SpinAsync(player, "10", Ct);
        }

        await game.PlayOutAsync(player, 0, Ct);

        // One left open, its free game unplayed: no line yet.
        await game.OrderAsync(player, OngDoOrders.FreeGame, null);
        var open = await game.SpinAsync(player, "10", Ct);
        if (open.Finished)
        {
            open = await game.SpinAsync(player, "10", Ct);
        }

        Assert.False(open.Finished);

        var lines = (await history.ReadPageAsync(player.Id, 0, 50, Ct)).Where(line => line.Service == "Ông Đồ").ToList();
        Assert.DoesNotContain(lines, line => line.Description.StartsWith("#OD" + open.SessionId.ToString(CultureInfo.InvariantCulture) + " ", StringComparison.Ordinal));
        var blank = Assert.Single(lines, line => line.Description.StartsWith("#OD" + lost.SessionId.ToString(CultureInfo.InvariantCulture) + " ", StringComparison.Ordinal));
        Assert.Equal(("#OD" + lost.SessionId.ToString(CultureInfo.InvariantCulture) + " - Cược 5,000, Thua 5,000", -5_000L), (blank.Description, blank.Change));
        var free = Assert.Single(lines, line => line.Description.StartsWith("#OD" + opened.SessionId.ToString(CultureInfo.InvariantCulture) + " ", StringComparison.Ordinal));
        Assert.Matches(new Regex("^" + Regex.Escape("#OD" + opened.SessionId.ToString(CultureInfo.InvariantCulture) + " - Cược 1,000, Kết quả : Vòng miễn phí, nổ ") + "(Hũ Lộc|Hũ Tài)(, Hũ (Lộc|Tài))*, Thắng [0-9,]+$"), free.Description);
        Assert.Contains("Hũ Lộc", free.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_finished_bi_ngo_session_is_one_line_in_its_words()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: BiNgoGame.Gid);
        var history = new GameHistory(db.App);
        var player = await game.Players.PlayerAsync(1_000_000_000, Ct);

        await game.OrderAsync(player, BiNgoOrders.Nothing, null);
        var lost = await game.SpinAsync(player, "10", Ct);

        // An order's Wild: its respins, counted.
        await game.OrderAsync(player, BiNgoOrders.Respin, null);
        var respun = await game.SpinAsync(player, "10", Ct);
        var respins = (await game.PlayOutAsync(player, 0, Ct)).Count(step => step.Command == PlayCommand.Respin);

        // The moon of "70" at 3, a free game ordered with the GRAND.
        await using (var moon = db.App.CreateCommand($"INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES ({player.Id}, 429, 7, '{BiNgoGame.Write(new BiNgoCarry(3))}')"))
        {
            Assert.Equal(1, await moon.ExecuteNonQueryAsync(Ct));
        }

        await game.OrderAsync(player, BiNgoOrders.FreeGame, JackpotTier.Grand);
        var grand = await game.SpinAsync(player, "70", Ct);
        await game.PlayOutAsync(player, 0, Ct);

        var lines = (await history.ReadPageAsync(player.Id, 0, 50, Ct)).Where(line => line.Service == "Bí Ngô Ma Quái").ToList();
        var blank = Assert.Single(lines, line => line.Description.StartsWith(BiNgo(lost.SessionId) + " ", StringComparison.Ordinal));
        Assert.Equal((BiNgo(lost.SessionId) + " - Cược 1,500, Thua 1,500", -1_500L), (blank.Description, blank.Change));
        var chain = Assert.Single(lines, line => line.Description.StartsWith(BiNgo(respun.SessionId) + " ", StringComparison.Ordinal));
        Assert.StartsWith(BiNgo(respun.SessionId) + $" - Cược 1,500, Kết quả : {respins} lượt respin", chain.Description, StringComparison.Ordinal);
        var free = Assert.Single(lines, line => line.Description.StartsWith(BiNgo(grand.SessionId) + " ", StringComparison.Ordinal));
        Assert.Matches(new Regex("^" + Regex.Escape(BiNgo(grand.SessionId) + " - Cược 150,000, Kết quả : ") + "([0-9]+ lượt respin, )?" + Regex.Escape("Vòng miễn phí, nổ hũ GRAND, Thắng ") + "[0-9,]+$"), free.Description);
    }

    [Fact]
    public async Task A_finished_frankenstein_session_is_one_line_in_its_words()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: FrankensteinGame.Gid);
        var history = new GameHistory(db.App);
        var player = await game.Players.PlayerAsync(1_000_000_000, Ct);

        await game.OrderAsync(player, FrankensteinOrders.Nothing, null);
        var lost = await game.SpinAsync(player, "10", Ct);

        // A free game ordered with the GRAND: its respins counted, its free game, its pop.
        await game.OrderAsync(player, FrankensteinOrders.FreeGame, JackpotTier.Grand);
        var grand = await game.SpinAsync(player, "40", Ct);
        var respins = (await game.PlayOutAsync(player, 0, Ct)).Count(step => step.Command == PlayCommand.Respin);

        var lines = (await history.ReadPageAsync(player.Id, 0, 50, Ct)).Where(line => line.Service == "Frankenstein").ToList();
        var blank = Assert.Single(lines, line => line.Description.StartsWith(Frankenstein(lost.SessionId) + " ", StringComparison.Ordinal));
        Assert.Equal((Frankenstein(lost.SessionId) + " - Cược 1,000, Thua 1,000", -1_000L), (blank.Description, blank.Change));
        var free = Assert.Single(lines, line => line.Description.StartsWith(Frankenstein(grand.SessionId) + " ", StringComparison.Ordinal));
        Assert.Matches(new Regex("^" + Regex.Escape(Frankenstein(grand.SessionId) + $" - Cược 10,000, Kết quả : {respins} lượt respin, Vòng miễn phí, nổ hũ GRAND, Thắng ") + "[0-9,]+$"), free.Description);
    }

    [Fact]
    public async Task A_finished_loc_ma_nhu_y_session_is_one_line_in_its_words()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: LocMaNhuYGame.Gid);
        var history = new GameHistory(db.App);
        var player = await game.Players.PlayerAsync(1_000_000_000, Ct);

        await game.OrderAsync(player, LocMaNhuYOrders.Nothing, null);
        var lost = await game.SpinAsync(player, "10", Ct);
        Assert.Equal(0, lost.Paid);

        // "Mã Đáo Thành Công": its free game and its pop, in the rules' words.
        await game.OrderAsync(player, LocMaNhuYOrders.FreeGame, JackpotTier.Grand);
        var grand = await game.SpinAsync(player, "70", Ct);
        await game.PlayOutAsync(player, 0, Ct);

        var lines = (await history.ReadPageAsync(player.Id, 0, 50, Ct)).Where(line => line.Service == "Lộc Mã Như Ý").ToList();
        var blank = Assert.Single(lines, line => line.Description.StartsWith(LocMaNhuY(lost.SessionId) + " ", StringComparison.Ordinal));
        Assert.Equal((LocMaNhuY(lost.SessionId) + " - Cược 1,000, Thua 1,000", -1_000L), (blank.Description, blank.Change));
        var free = Assert.Single(lines, line => line.Description.StartsWith(LocMaNhuY(grand.SessionId) + " ", StringComparison.Ordinal));
        Assert.Matches(new Regex("^" + Regex.Escape(LocMaNhuY(grand.SessionId) + " - Cược 100,000, Kết quả : Vòng miễn phí, Mã Đáo Thành Công - nổ hũ GRAND, Thắng ") + "[0-9,]+$"), free.Description);
    }

    [Fact]
    public async Task A_finished_momotaro_session_is_one_line_in_its_words()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: MomotaroGame.Gid);
        var history = new GameHistory(db.App);
        var player = await game.Players.PlayerAsync(1_000_000_000, Ct);

        await game.OrderAsync(player, MomotaroOrders.Nothing, null);
        var lost = await game.SpinAsync(player, "10", Ct);

        // The bar of "40" at 9 and a free game ordered with the GRAND: its respins counted, its free game, its pop.
        await using (var bar = db.App.CreateCommand($"INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES ({player.Id}, 432, 4, '{MomotaroGame.Write(new MomotaroCarry(9))}')"))
        {
            Assert.Equal(1, await bar.ExecuteNonQueryAsync(Ct));
        }

        await game.OrderAsync(player, MomotaroOrders.FreeGame, JackpotTier.Grand);
        var grand = await game.SpinAsync(player, "40", Ct);
        var respins = (await game.PlayOutAsync(player, 0, Ct)).Count(step => step.Command == PlayCommand.Respin);

        var lines = (await history.ReadPageAsync(player.Id, 0, 50, Ct)).Where(line => line.Service == "Momotaro").ToList();
        var blank = Assert.Single(lines, line => line.Description.StartsWith(Momotaro(lost.SessionId) + " ", StringComparison.Ordinal));
        Assert.Equal((Momotaro(lost.SessionId) + " - Cược 1,000, Thua 1,000", -1_000L), (blank.Description, blank.Change));
        var free = Assert.Single(lines, line => line.Description.StartsWith(Momotaro(grand.SessionId) + " ", StringComparison.Ordinal));
        var said = Regex.Escape(Momotaro(grand.SessionId) + " - Cược 10,000, Kết quả : ") + (respins > 0 ? Regex.Escape($"{respins} lượt respin, ") : string.Empty)
            + Regex.Escape("Vòng miễn phí, nổ hũ GRAND, Thắng ");
        Assert.Matches(new Regex("^" + said + "[0-9,]+$"), free.Description);
    }

    private static string Momotaro(long sessionId) => "#MM" + sessionId.ToString(CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_finished_lan_sinh_session_is_one_line_in_its_words()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: LanSinhGame.Gid);
        var history = new GameHistory(db.App);
        var player = await game.Players.PlayerAsync(1_000_000_000, Ct);

        await game.OrderAsync(player, LanSinhOrders.Nothing, null);
        var lost = await game.SpinAsync(player, "10", Ct);
        await game.OrderAsync(player, LanSinhOrders.Envelopes, JackpotTier.Grand);
        var grand = await game.SpinAsync(player, "a0", Ct);
        await game.PlayOutAsync(player, 0, Ct);
        await game.OrderAsync(player, LanSinhOrders.FreeSpins8, null);
        var free = await game.SpinAsync(player, "50", Ct);
        await game.PlayOutAsync(player, 0, Ct);

        var lines = (await history.ReadPageAsync(player.Id, 0, 50, Ct)).Where(line => line.Service == "Lân Sinh Phú Quý").ToList();
        Assert.Equal(3, lines.Count);
        var blank = Assert.Single(lines, line => line.Description.StartsWith(LanSinh(lost.SessionId) + " ", StringComparison.Ordinal));
        Assert.Equal((LanSinh(lost.SessionId) + " - Cược 1,000, Thua 1,000", -1_000L), (blank.Description, blank.Change));
        var pop = Assert.Single(lines, line => line.Description.StartsWith(LanSinh(grand.SessionId) + " ", StringComparison.Ordinal));
        Assert.Matches(new Regex("^" + Regex.Escape(LanSinh(grand.SessionId) + " - Cược 1,000,000, Kết quả : ") + "(Vòng miễn phí, )?" + Regex.Escape("Lì Xì Phát Lộc nổ hũ GRAND, Thắng ") + "[0-9,]+$"), pop.Description);
        var spins = Assert.Single(lines, line => line.Description.StartsWith(LanSinh(free.SessionId) + " ", StringComparison.Ordinal));
        Assert.StartsWith(LanSinh(free.SessionId) + " - Cược 20,000, Kết quả : Vòng miễn phí", spins.Description, StringComparison.Ordinal);
    }

    private static string LanSinh(long sessionId) => "#LS" + sessionId.ToString(CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_finished_tay_du_session_is_one_line_in_its_words()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: TayDuGame.Gid);
        var history = new GameHistory(db.App);
        var player = await game.Players.PlayerAsync(1_000_000_000, Ct);

        await game.OrderAsync(player, TayDuOrders.Nothing, null);
        var lost = await game.SpinAsync(player, "10", Ct);
        await game.OrderAsync(player, TayDuOrders.Peaches, JackpotTier.Grand);
        var grand = await game.SpinAsync(player, "60", Ct);
        await game.PlayOutAsync(player, 0, Ct);
        await game.OrderAsync(player, TayDuOrders.FreeGame, null);
        var free = await game.SpinAsync(player, "50", Ct);
        await game.PlayOutAsync(player, 0, Ct);

        var lines = (await history.ReadPageAsync(player.Id, 0, 50, Ct)).Where(line => line.Service == "Tây Du").ToList();
        Assert.Equal(3, lines.Count);
        var blank = Assert.Single(lines, line => line.Description.StartsWith(TayDu(lost.SessionId) + " ", StringComparison.Ordinal));
        Assert.Equal((TayDu(lost.SessionId) + " - Cược 2,000, Thua 2,000", -2_000L), (blank.Description, blank.Change));
        var pop = Assert.Single(lines, line => line.Description.StartsWith(TayDu(grand.SessionId) + " ", StringComparison.Ordinal));
        Assert.Matches(new Regex("^" + Regex.Escape(TayDu(grand.SessionId) + " - Cược 500,000, Kết quả : Tiệc Bàn Đào nổ hũ GRAND, ") + "(Đại Náo Thiên Cung, )?" + "Thắng [0-9,]+$"), pop.Description);
        var spins = Assert.Single(lines, line => line.Description.StartsWith(TayDu(free.SessionId) + " ", StringComparison.Ordinal));
        Assert.StartsWith(TayDu(free.SessionId) + " - Cược 100,000, Kết quả : ", spins.Description, StringComparison.Ordinal);
        Assert.Contains("Đại Náo Thiên Cung", spins.Description, StringComparison.Ordinal);
    }

    // TD is Trên Dưới's: Tây Du's lines are TY (docs/THIET-KE-SLOT-CC30-WAYS.md TD12).
    private static string TayDu(long sessionId) => "#TY" + sessionId.ToString(CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_finished_santa_session_is_one_line_in_its_words_a_bought_one_by_its_price()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: SantaGame.Gid);
        var history = new GameHistory(db.App);
        var player = await game.Players.PlayerAsync(1_000_000_000, Ct);

        await game.OrderAsync(player, SantaOrders.Nothing, null);
        var lost = await game.SpinAsync(player, "10", Ct);
        await game.OrderAsync(player, SantaOrders.FreeGame, JackpotTier.Grand);
        var grand = await game.SpinAsync(player, "40", Ct);
        await game.PlayOutAsync(player, 0, Ct);
        var bought = await game.SpinAsync(player, "41", Ct);
        await game.PlayOutAsync(player, 0, Ct);

        var lines = (await history.ReadPageAsync(player.Id, 0, 50, Ct)).Where(line => line.Service == "Santa Hậu Đậu").ToList();
        Assert.Equal(3, lines.Count);
        var blank = Assert.Single(lines, line => line.Description.StartsWith(Santa(lost.SessionId) + " ", StringComparison.Ordinal));
        Assert.Equal((Santa(lost.SessionId) + " - Cược 1,000, Thua 1,000", -1_000L), (blank.Description, blank.Change));
        var pop = Assert.Single(lines, line => line.Description.StartsWith(Santa(grand.SessionId) + " ", StringComparison.Ordinal));
        Assert.Matches(new Regex("^" + Regex.Escape(Santa(grand.SessionId) + " - Cược 10,000, Kết quả : Vòng miễn phí, nổ hũ GRAND, Thắng ") + "[0-9,]+$"), pop.Description);
        var buy = Assert.Single(lines, line => line.Description.StartsWith(Santa(bought.SessionId) + " ", StringComparison.Ordinal));
        Assert.Matches(new Regex("^" + Regex.Escape(Santa(bought.SessionId) + " - Cược 1,000,000, Kết quả : Mua vòng miễn phí") + "(, nổ hũ GRAND)?, (Thắng|Thua) [0-9,]+$"), buy.Description);
    }

    private static string Santa(long sessionId) => "#SA" + sessionId.ToString(CultureInfo.InvariantCulture);

    private static string BiNgo(long sessionId) => "#BN" + sessionId.ToString(CultureInfo.InvariantCulture);

    private static string Frankenstein(long sessionId) => "#FK" + sessionId.ToString(CultureInfo.InvariantCulture);

    private static string LocMaNhuY(long sessionId) => "#LM" + sessionId.ToString(CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_finished_tu_than_thu_session_is_one_line_in_its_words()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: TuThanThuGame.Gid);
        var history = new GameHistory(db.App);
        var player = await game.Players.PlayerAsync(1_000_000_000, Ct);

        await game.OrderAsync(player, TuThanThuOrders.Nothing, null);
        var lost = await game.SpinAsync(player, "10", Ct);

        // An order to the GRAND: its chain, counted, and the pop.
        await game.OrderAsync(player, TuThanThuOrders.Jackpot, JackpotTier.Grand);
        var grand = await game.SpinAsync(player, "40", Ct);
        var steps = (await game.PlayOutAsync(player, 0, Ct)).Count;

        var lines = (await history.ReadPageAsync(player.Id, 0, 50, Ct)).Where(line => line.Service == "Tứ Thần Thú").ToList();
        var blank = Assert.Single(lines, line => line.Description.StartsWith(TuThanThu(lost.SessionId) + " ", StringComparison.Ordinal));
        Assert.Equal((TuThanThu(lost.SessionId) + " - Cược 1,000, Thua 1,000", -1_000L), (blank.Description, blank.Change));
        var popped = Assert.Single(lines, line => line.Description.StartsWith(TuThanThu(grand.SessionId) + " ", StringComparison.Ordinal));
        Assert.Matches(
            new Regex("^" + Regex.Escape(TuThanThu(grand.SessionId) + $" - Cược 20,000, Kết quả : Rơi tầng {steps} bước, nổ hũ GRAND, Thắng ") + "[0-9,]+$"),
            popped.Description);
    }

    private static string TuThanThu(long sessionId) => "#TU" + sessionId.ToString(CultureInfo.InvariantCulture);

    private static string Code(long sessionId) => "#NT" + sessionId.ToString(CultureInfo.InvariantCulture);

    private static string Money(long amount) => amount.ToString("#,0", CultureInfo.InvariantCulture);

    private static (string Description, long Change) Single(List<HistoryLine> lines, long sessionId)
    {
        var line = Assert.Single(lines, line => line.Description.StartsWith(Code(sessionId) + " ", StringComparison.Ordinal));
        return (line.Description, line.Change);
    }
}
