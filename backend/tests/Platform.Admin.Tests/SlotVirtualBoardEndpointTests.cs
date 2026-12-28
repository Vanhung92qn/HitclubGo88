using System.Net;
using System.Net.Http.Json;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.KhungLong;
using Games.Slots.Witcher;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// The virtual jackpot history's switch over HTTP (<c>POST /api/admin/slots/{id}/virtual</c>), through the real admin host and database:
/// the route serves every game that has such a board — the mini and big slots, and each version of the cc30 family with a jackpot
/// (V1129) —, and a game without one is 404 with nothing written. The family's own page writes through this route: it answered 404 for
/// all of them until the page was played in a browser (2026-12-29), while the class it calls took them.
/// </summary>
public sealed class SlotVirtualBoardEndpointTests(PostgresFixture fixture)
{
    // The lab's sign-up closed: turning a board on acts.
    private static readonly Dictionary<string, string?> Settings = new() { ["Identity:RegistrationOpen"] = "false" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_switch_serves_every_slot_with_a_virtual_board_and_no_other_game()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System, Settings);
        using var client = await admin.SignedInAsync(Ct);

        // Every version of the family with a jackpot, and a mini slot beside them: off, then on again, each in the books.
        var served = Cc30Slots.All.Where(slot => slot.Jackpots.Tiers.Count > 0).Select(slot => (int)slot.GameId).Append(SlotMachines.ThanTaiWildPopsGid).ToList();
        Assert.Equal(14, served.Count);
        Assert.Contains((int)WitcherGame.Gid, served);
        foreach (var game in served)
        {
            foreach (var on in new[] { false, true })
            {
                using var set = await SetAsync(client, admin.Csrf, game, on);
                Assert.True(set.StatusCode == HttpStatusCode.NoContent, $"{game} {on}: {(int)set.StatusCode} {await set.Content.ReadAsStringAsync(Ct)}");
                Assert.Equal($"{on}|True", await db.ScalarAsync<string>(
                    $"SELECT (CASE WHEN enabled THEN 'True' ELSE 'False' END) || '|' || (CASE WHEN changed_by LIKE 'admin:%' THEN 'True' ELSE 'False' END) FROM game.slot_virtual_board WHERE game_id = {game}"));
            }
        }

        Assert.Equal(2L * served.Count, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'slot.virtual.set'"));

        // A version with no jackpot, a table game, no game at all: none has a board.
        foreach (var game in new[] { (int)KhungLongGame.Gid, 100, 999 })
        {
            using var refused = await SetAsync(client, admin.Csrf, game, on: true);
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        }

        Assert.Equal(2L * served.Count, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'slot.virtual.%'"));
    }

    private static async Task<HttpResponseMessage> SetAsync(HttpClient client, string? csrf, int game, bool on)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/admin/slots/{game}/virtual", UriKind.Relative))
        {
            Content = JsonContent.Create(new { enabled = on }),
        };
        request.Headers.Add("X-CSRF-Token", csrf);
        return await client.SendAsync(request, Ct);
    }
}
