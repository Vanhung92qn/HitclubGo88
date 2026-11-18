using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Infrastructure.Games.Live;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// The worker's live seed, read from the relogin's <c>seed.json</c> (docs/THIET-KE-LIVE.md §4.1): nothing served before a first
/// good read, both Sunwin games served from the one account-scoped frame, a bad or partial file never blanks the seed served, a
/// change bumps the generation (the feeds reconnect in place), and an old file is said to be stale but still served. On a
/// temporary directory; no database.
/// </summary>
public sealed class LiveSeedFileTests : IDisposable
{
    private const string Frame = """[1,"Livestream","player","",{"info":"{\"username\":\"player\"}","signature":"sg","pid":4,"subi":true}]""";
    private const string TxUrl = "wss://ws-taixiu-ls.azhkthg1.com/websocket?token=ws-tx";
    private const string XdUrl = "wss://ws-xocdia-ls.azhkthg1.com/websocket?token=ws-xd";

    private readonly string _directory = Directory.CreateTempSubdirectory("live-seed-").FullName;
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 11, 12, 8, 0, 0, TimeSpan.Zero));

    private string SeedPath => Path.Combine(_directory, LiveSeedFile.FileName);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Before_any_seed_nothing_is_served_and_the_state_says_why()
    {
        var seed = NewSeed();

        Assert.Equal(LiveSeedState.Missing, seed.Reload());
        Assert.Null(seed.Current(305));
        Assert.Null(seed.Current(306));
        Assert.Null(seed.AccessToken);
        Assert.Equal(0, seed.Generation);
    }

    [Fact]
    public void A_whole_seed_serves_both_games_from_the_one_frame()
    {
        Write("at-1", Frame, TxUrl, XdUrl);
        var seed = NewSeed();

        Assert.Equal(LiveSeedState.Fresh, seed.Reload());
        Assert.Equal(new FeedSeed(Frame, TxUrl, 1), seed.Current(305));
        Assert.Equal(new FeedSeed(Frame, XdUrl, 1), seed.Current(306));
        Assert.Null(seed.Current(323));
        Assert.Equal("at-1", seed.AccessToken);
    }

    [Fact]
    public void The_Xoc_Dia_socket_takes_the_Tai_Xiu_url_when_the_seed_names_none()
    {
        Write("at-1", Frame, TxUrl, xdUrl: null);
        var seed = NewSeed();
        seed.Reload();

        Assert.Equal(TxUrl, seed.Current(306)!.Value.WsUrl);
    }

    [Fact]
    public void A_partial_or_broken_file_keeps_the_last_good_seed()
    {
        Write("at-1", Frame, TxUrl, XdUrl);
        var seed = NewSeed();
        seed.Reload();

        File.WriteAllText(SeedPath, """{"accessToken":"at-2","authFrame":"[1,""");
        Assert.Equal(LiveSeedState.Invalid, seed.Reload());
        File.Delete(SeedPath);
        Assert.Equal(LiveSeedState.Missing, seed.Reload());

        Assert.Equal(new FeedSeed(Frame, TxUrl, 1), seed.Current(305));
        Assert.Equal("at-1", seed.AccessToken);
        Assert.Equal(1, seed.Generation);
    }

    [Fact]
    public void A_changed_seed_bumps_the_generation_once_and_an_unchanged_one_never()
    {
        Write("at-1", Frame, TxUrl, XdUrl);
        var seed = NewSeed();
        seed.Reload();
        seed.Reload();
        Assert.Equal(1, seed.Generation);

        Write("at-2", Frame, TxUrl.Replace("ws-tx", "ws-tx-2", StringComparison.Ordinal), XdUrl);
        seed.Reload();
        seed.Reload();

        Assert.Equal(2, seed.Generation);
        Assert.Equal(2, seed.Current(305)!.Value.Generation);
        Assert.Equal("at-2", seed.AccessToken);
    }

    [Fact]
    public void A_seed_the_relogin_has_not_rewritten_for_three_quarters_of_an_hour_is_stale_but_still_served()
    {
        Write("at-1", Frame, TxUrl, XdUrl);
        var seed = NewSeed();
        _clock.Now += LiveSeedFile.StaleAfter + TimeSpan.FromSeconds(1);

        Assert.Equal(LiveSeedState.Stale, seed.Reload());
        Assert.Equal(new FeedSeed(Frame, TxUrl, 1), seed.Current(305));
    }

    [Theory]
    [InlineData(null, Frame, TxUrl)]                                               // no access token: the C5 feeds could not mint
    [InlineData("at-1", """[2,"Livestream"]""", TxUrl)]                              // not the zone's login frame
    [InlineData("at-1", """[1,"Simms","","",{}]""", TxUrl)]                          // another zone's login
    [InlineData("at-1", Frame, "https://ws-taixiu-ls.azhkthg1.com/websocket?token=x")] // not a socket URL
    [InlineData("at-1", Frame, "wss://ws-taixiu-ls.azhkthg1.com/websocket")]          // no token on the socket URL
    public void A_seed_that_is_not_the_relogins_whole_seed_is_never_served(string? accessToken, string frame, string txUrl)
    {
        Write(accessToken, frame, txUrl, XdUrl);
        var seed = NewSeed();

        Assert.Equal(LiveSeedState.Invalid, seed.Reload());
        Assert.Null(seed.Current(305));
        Assert.Equal(0, seed.Generation);
    }

    private LiveSeedFile NewSeed() => new(_directory, _clock, NullLogger<LiveSeedFile>.Instance);

    // As the relogin promotes it: written whole, then its modification time is "now" on the test's clock.
    private void Write(string? accessToken, string frame, string txUrl, string? xdUrl)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, string?>
        {
            ["accessToken"] = accessToken,
            ["authFrame"] = frame,
            ["txUrl"] = txUrl,
            ["xdUrl"] = xdUrl,
        });
        File.WriteAllText(SeedPath, json);
        File.SetLastWriteTimeUtc(SeedPath, _clock.Now.UtcDateTime);
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
