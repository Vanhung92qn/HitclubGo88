using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.Volta.Classic;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Tests;

/// <summary>
/// Volta 313's match on a generation-B host (docs/cong/THIET-KE-VOLTA-DOI-B.md §2, W4, §8.1 câu 3; step V2), on its socket and its REST list: the
/// MD5 from the first frame; the result code only once the money's mirror holds the winner — not while the feed alone has written it —; playing
/// once the match has started and its clip came.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_volta_match_is_told_its_md5_its_result_code_once_the_money_settled_and_playing_once_its_clip_came()
    {
        await using var host = await HostAsync(
            settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
            services: services =>
            {
                services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
                services.AddSingleton(TimeProvider.System);
            });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(Volta, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync("voltamatch1", "voltamatchshow1");
        var signature = player.Tokens.Signature;
        var desk = host.Server.Services.GetRequiredService<ILiveBetDesk>();
        using var http = host.Server.CreateClient();
        http.DefaultRequestHeaders.Add("token", signature);

        // The feed's writes: its frame, the match with its MD5 and no clip yet, the mirror's round closing at the match's start — 12 s from now.
        const long match = 9_000_000_000_313_888;
        const string md5 = "6ad3c6baccc2cd9c4bdf6206cd7c918c";
        const string code = "Iq_{0,1}_zq";
        var store = new VoltaMatchStore(host.Db.App);
        var mirror = new LiveRoundStore(host.Db.App);
        var start = new DateTimeOffset(await host.Db.ScalarAsync<DateTime>("SELECT date_trunc('second', clock_timestamp() + interval '12 seconds')"), TimeSpan.Zero);
        await store.RecordFrameAsync(Volta, "https://player.example", Ct);
        await store.RecordMatchAsync(VoltaMatchSighting.Of(Volta, match, "Portugal", "England", start, null, null, null, null, md5, null, null)!, Ct);
        await mirror.OpenAsync(Volta, match, DateTimeOffset.UtcNow, start, null, false, "Portugal – England", Ct);
        await EventuallyAsync(() => desk.TableOf(Volta)?.Table.Round is { Status: LiveBetRoundStatus.Open, SessionId: match });

        // Before its start: the MD5, on the socket and on the REST list; not playing; no code.
        using var page = await host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, $"/ws/volta?token={signature}"), Ct);
        var coming = await ReceiveVoltaMatchAsync(page, shown => shown.GetProperty("8").GetInt64() == match);
        Assert.Equal(md5, coming.GetProperty("29").GetString());
        Assert.False(coming.GetProperty("1").GetBoolean());
        Assert.False(coming.TryGetProperty("30", out _));
        var listed = await ListedVoltaMatchAsync(http, match);
        Assert.Equal(md5, listed.GetProperty("29").GetString());
        Assert.False(listed.TryGetProperty("30", out _));

        // The feed writes the match's end in one go — its finish, its clip, its result code — while the mirror has no result yet. A frame that
        // says playing before 10 s past the start was made from that row (only its clip turns field 1 on so early): it must not tell the code.
        await store.RecordMatchAsync(VoltaMatchSighting.Of(Volta, match, "Portugal", "England", start, start.AddSeconds(40), null, null,
            "https://clip.example/1.m3u8", null, code, null)!, Ct);
        var playing = await ReceiveVoltaMatchAsync(page, shown => shown.GetProperty("1").GetBoolean());
        var seenAt = DateTimeOffset.UtcNow;
        Assert.True(seenAt < start + VoltaClassicSimmsJsonFrames.ClipWait, $"playing seen at {seenAt:O}, start {start:O}: too late to tell the clip did it");
        Assert.Equal(md5, playing.GetProperty("29").GetString());
        Assert.False(playing.TryGetProperty("25", out _));
        Assert.False(playing.TryGetProperty("30", out _));

        // The mirror's result: the winner, the finish and the code together, on the socket and on the REST list.
        await EventuallyAsync(() => desk.TableOf(Volta)?.Table.Round is { Status: LiveBetRoundStatus.Closed, SessionId: match }, seconds: 30);
        await mirror.SettleAsync(Volta, match, "Portugal\tEngland\t0\t1", null, null, null, false, DateTimeOffset.UtcNow, Ct);
        var decided = await ReceiveVoltaMatchAsync(page, shown => shown.TryGetProperty("25", out _));
        Assert.Equal(2, decided.GetProperty("25").GetInt32());
        Assert.Equal(VoltaClassicFrames.Iso(start.AddSeconds(40)), decided.GetProperty("28").GetString());
        Assert.Equal(code, decided.GetProperty("30").GetString());
        Assert.Equal(md5, decided.GetProperty("29").GetString());
        Assert.True(decided.GetProperty("1").GetBoolean());
        Assert.Equal(code, (await ListedVoltaMatchAsync(http, match)).GetProperty("30").GetString());
    }

    /// <summary>The match <c>/volta</c> lists, once it is <paramref name="match"/>.</summary>
    private static async Task<JsonElement> ListedVoltaMatchAsync(HttpClient http, long match)
    {
        JsonElement found = default;
        await EventuallyAsync(async () =>
        {
            using var leagues = JsonDocument.Parse(await http.GetStringAsync("/volta/volta", Ct));
            var matches = leagues.RootElement[0].GetProperty("2");
            if (matches.GetArrayLength() == 0 || matches[0].GetProperty("8").GetInt64() != match)
            {
                return false;
            }

            found = matches[0].Clone();
            return true;
        });
        return found;
    }
}
