using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Slots.BiNgo;
using Games.Slots.Cc30;
using Games.Slots.Frankenstein;
using Games.Slots.LanSinh;
using Games.Slots.LocMaNhuY;
using Games.Slots.Momotaro;
using Games.Slots.NaTra;
using Games.Slots.OngDo;
using Games.Slots.Santa;
using Games.Slots.TayDu;
using Games.Slots.TuThanThu;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Slots;
using Platform.GameHost.Games.Slots.BiNgo;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.Frankenstein;
using Platform.GameHost.Games.Slots.LanSinh;
using Platform.GameHost.Games.Slots.LocMaNhuY;
using Platform.GameHost.Games.Slots.Momotaro;
using Platform.GameHost.Games.Slots.NaTra;
using Platform.GameHost.Games.Slots.OngDo;
using Platform.GameHost.Games.Slots.Santa;
using Platform.GameHost.Games.Slots.TayDu;
using Platform.GameHost.Games.Slots.TuThanThu;
using Platform.GameHost.Realtime.Dialects;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Ledger.Tests.Cc30Slot;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Slots;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// The admin's Slot section, step C (docs/THIET-KE-ADMIN-SLOT.md §9), for all 17 games: the only check of the frames no runner plays with an
/// admin — Mini Slot (199, 202, 219), the big slots (204, 205, 217, 218), cascade (411, 431) — and a second one of the cc30 versions the
/// real client plays beside the admin page (e2e/slot-admin-grid.mjs). Real rows are played on a real database by the games' own stores; each is read
/// back as the page reads it (<see cref="SlotSectionAdmin"/>, backoffice_app) and told as the client hears it (the version's wire: a spin's
/// <c>sbs</c>, a step's <c>mx</c>). The pairs go to a file (<c>SLOT_ADMIN_GRID_ROWS</c>, or slot-admin-grid-rows.json beside the tests) that
/// e2e/slot-admin-grid-rows.mjs reads with the page's own grid code (web/src/slotGrid.ts): the grid the page draws must be the client's,
/// cell for cell. Here: every row played is one the page reads, with a grid the client's size.
/// </summary>
public sealed class SlotAdminGridTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_row_played_is_read_by_the_page_with_the_grid_the_client_heard()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var section = new SlotSectionAdmin(backoffice, BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId), TimeProvider.System);
        var pairs = new JsonArray();

        // The seven spin games: paid spins at each one's lowest stake, on every line it has.
        var spins = await SlotWorld.CreateAsync(db, Ct);
        foreach (var wire in SocketDialects.SunwinSlots.All)
        {
            var machine = wire.Machine;
            await spins.OpenAsync(machine.GameId, Ct);
            var player = await spins.Players.PlayerAsync(Funds, Ct);
            int[] lines = [.. Enumerable.Range(0, Math.Max(1, machine.Lines.Count))];
            for (var i = 0; i < 12; i++)
            {
                var taken = (await spins.SpinAsync(player, machine.GameId, machine.Stakes[0], lines, Ct)).Taken
                    ?? throw new Xunit.Sdk.XunitException($"A spin of {machine.GameId} was refused.");
                var read = JsonNode.Parse(await section.SpinAsync(taken.SpinId, Ct) ?? throw new Xunit.Sdk.XunitException($"The page does not read spin {taken.SpinId}."))!;
                var sbs = BodyOf(wire.Spun(taken))["sbs"]!.AsArray();
                Assert.Equal(sbs.Count, read["symbols"]!.AsArray().Count);
                pairs.Add(new JsonObject
                {
                    ["game"] = machine.GameId,
                    ["kind"] = "spin",
                    ["id"] = taken.SpinId,
                    ["page"] = read["symbols"]!.DeepClone(),
                    ["client"] = sbs.DeepClone(),
                });
            }
        }

        // The ten cc30 versions: each one's orders for its features (as its session store tests give them), drawn spins, then a session left
        // open (its shown seen as the page sees an open session's: what it drew ahead taken out). Every step played to the end, tumble by tumble.
        var steps = 0;
        foreach (var version in Cc30Versions)
        {
            var (gameId, frames, bet, orders) = version;
            var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: gameId);
            var player = await world.Players.PlayerAsync(Funds, Ct);
            var userId = player.Id.ToString(CultureInfo.InvariantCulture);
            for (var p = 0; p < orders.Length; p++)
            {
                // An order may wait over several paid spins (Ông Đồ's gold, Momotaro's bar): one waits at a time (uq_cc30_slot_force_waiting).
                if (orders[p] is { } order
                    && await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_force WHERE game_id = {gameId} AND player_id = {player.Id} AND status = 1") == 0)
                {
                    await world.OrderAsync(player, order.Kind, order.Tier);
                }

                var played = new List<Cc30SlotPlayed> { await world.SpinAsync(player, bet, Ct) };
                var leaveOpen = p == orders.Length - 1;
                while (await world.Store.OpenSessionOfAsync(player.Id, gameId, Ct) is { } open && !(leaveOpen && played.Count >= 3))
                {
                    var result = await world.StepAsync(player, open.Next, world.ArgumentFor(open, 1), Ct);
                    played.Add(result.Played ?? throw new Xunit.Sdk.XunitException($"Step {open.Version + 1} of {gameId} was refused: {result.Refusal}."));
                }

                var read = JsonNode.Parse(await section.SessionAsync(played[0].SessionId, Ct)
                    ?? throw new Xunit.Sdk.XunitException($"The page does not read session {played[0].SessionId}."))!;
                Assert.Equal(await world.Store.OpenSessionOfAsync(player.Id, gameId, Ct) is not null, read["open"]!.GetValue<bool>());
                var shown = read["steps"]!.AsArray();
                Assert.Equal(played.Count, shown.Count);
                foreach (var step in played)
                {
                    var mx = frames.Step(step, userId)["mx"]?.AsArray();
                    if (mx is null)
                    {
                        continue;
                    }

                    var page = shown.Single(s => s!["version"]!.GetValue<int>() == step.Version)!;
                    pairs.Add(new JsonObject
                    {
                        ["game"] = gameId,
                        ["kind"] = "step",
                        ["id"] = step.SessionId,
                        ["version"] = step.Version,
                        ["command"] = (int)step.Command,
                        ["open"] = read["open"]!.GetValue<bool>(),
                        ["page"] = page["shown"]!.DeepClone(),
                        ["client"] = mx.DeepClone(),
                    });
                    steps++;
                }
            }
        }

        Assert.True(steps > 100, $"The cc30 sessions told {steps} grids.");
        var path = Environment.GetEnvironmentVariable("SLOT_ADMIN_GRID_ROWS") is { Length: > 0 } given
            ? given
            : Path.Combine(AppContext.BaseDirectory, "slot-admin-grid-rows.json");
        await File.WriteAllTextAsync(path, pairs.ToJsonString(new JsonSerializerOptions { WriteIndented = false }), Ct);
    }

    // Each cc30 version: its frames, a bet its store tests spin, its orders (null: a drawn spin); the last is the session left open.
    private static readonly (short Gid, ICc30SlotFrames Frames, string Bet, (short Kind, JackpotTier? Tier)?[] Orders)[] Cc30Versions =
    [
        (NaTraGame.Gid, new NaTraFrames(), "11",
         [Order(NaTraOrders.FreeOption), Order(NaTraOrders.JackpotPick, JackpotTier.Mini), null, null, null, null, Order(NaTraOrders.JackpotPick, JackpotTier.Grand)]),
        (OngDoGame.Gid, new OngDoFrames(), "10",
         [Order(OngDoOrders.FreeGame, JackpotTier.Major), null, null, Order(OngDoOrders.Nothing), null, null, Order(OngDoOrders.FreeGame)]),
        (BiNgoGame.Gid, new BiNgoFrames(), "70",
         [Order(BiNgoOrders.FreeGame), Order(BiNgoOrders.Respin), null, null, null, null, Order(BiNgoOrders.Respin)]),
        (FrankensteinGame.Gid, new FrankensteinFrames(), "40",
         [Order(FrankensteinOrders.FreeGame, JackpotTier.Grand), null, null, null, null, Order(FrankensteinOrders.FreeGame, JackpotTier.Grand)]),
        (MomotaroGame.Gid, new MomotaroFrames(), "70",
         [Order(MomotaroOrders.Dog), Order(MomotaroOrders.FreeGame, JackpotTier.Grand), null, null, null, null, null, Order(MomotaroOrders.Dog)]),
        (LanSinhGame.Gid, new LanSinhFrames(), "60",
         [Order(LanSinhOrders.FreeSpins8), Order(LanSinhOrders.Envelopes, JackpotTier.Grand), null, null, null, null, Order(LanSinhOrders.FreeSpins8)]),
        (TayDuGame.Gid, new TayDuFrames(), "50",
         [Order(TayDuOrders.FreeGame), Order(TayDuOrders.Peaches, JackpotTier.Major), null, null, null, null, Order(TayDuOrders.FreeGame)]),
        (TuThanThuGame.Gid, new TuThanThuFrames(), "40",
         [Order(TuThanThuOrders.Turtle), Order(TuThanThuOrders.Dragon), Order(TuThanThuOrders.Tiger), Order(TuThanThuOrders.Phoenix), null, null, null, null, Order(TuThanThuOrders.Dragon)]),
        (SantaGame.Gid, new SantaFrames(), "40", [Order(SantaOrders.FreeGame), null, null, null, null, Order(SantaOrders.FreeGame)]),
        (LocMaNhuYGame.Gid, new LocMaNhuYFrames(), "70",
         [Order(LocMaNhuYOrders.FreeGame, JackpotTier.Grand), Order(LocMaNhuYOrders.Nothing), null, null, null, null, Order(LocMaNhuYOrders.FreeGame)]),
    ];

    private static (short Kind, JackpotTier? Tier)? Order(short kind, JackpotTier? tier = null) => (kind, tier);

    // A frame [type, zone, …, body]: its body, the object that holds the grid.
    private static JsonObject BodyOf(JsonArray frame) =>
        frame.OfType<JsonObject>().SingleOrDefault(o => o.ContainsKey("sbs"))
        ?? frame.OfType<JsonObject>().Select(o => o.Select(entry => entry.Value).OfType<JsonObject>().SingleOrDefault(inner => inner.ContainsKey("sbs"))).Single(o => o is not null)!;
}
