using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Hit;

namespace Platform.Ledger.Tests.Live.Hit;

/// <summary>
/// The monitor's recorder of the HITCLUB feed's frames around jackpot rounds (docs/cong/THIET-KE-LIVE-DOI-B.md §7 measurement 8):
/// the secrets never reach the file, it stops at its caps, and a write that fails never stops the feed.
/// </summary>
public sealed class HitFrameRecorderTests : IDisposable
{
    private static readonly HitGame TaiXiu = HitGame.TaiXiu(1310, "https://hit.test");

    private static readonly HitFrameSecrets Secrets = new(HitUpstream.Token, HitUpstream.AccountId);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "hit-frames-" + Guid.NewGuid().ToString("N"));

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void The_token_and_the_account_id_are_masked_wherever_they_stand_and_nothing_else_is()
    {
        var recorder = new HitFrameRecorder(_directory, _clock, new HitHeardLog<HitFrameRecorder>(_clock));
        var frame = $$"""[5,{"cmd":15005,"sid":9,"iJp":true,"uid":{{HitUpstream.AccountId}},"u":"{{HitUpstream.AccountId}}","at":"{{HitUpstream.Token}}","note":"x{{HitUpstream.Token}}y","n":{{HitUpstream.AccountId}}1,"tJpV":123456}]""";

        recorder.Heard(TaiXiu, 15005, 9, isJackpot: true, frame, Secrets);

        var text = File.ReadAllText(recorder.PathOf(1310));
        Assert.DoesNotContain(HitUpstream.Token, text, StringComparison.Ordinal);
        var written = Frames(recorder).Single();
        Assert.Equal(
            $$"""[5,{"cmd":15005,"sid":9,"iJp":true,"uid":***account***,"u":"***account***","at":"***token***","note":"x***token***y","n":{{HitUpstream.AccountId}}1,"tJpV":123456}]""",
            written.Frame);
        Assert.Equal(("jackpot", 15005, 9L), (written.Capture, written.Cmd, written.Sid));
    }

    [Fact]
    public void Five_jackpot_rounds_a_game_from_their_opening_to_the_next_and_its_first_ordinary_round_are_recorded_then_nothing()
    {
        var recorder = new HitFrameRecorder(_directory, _clock, new HitHeardLog<HitFrameRecorder>(_clock));
        for (var sid = 1L; sid <= 9; sid++)
        {
            var jackpot = sid is not (2 or 4);
            recorder.Heard(TaiXiu, 15005, sid, jackpot, Frame(15005, sid), Secrets);
            recorder.Heard(TaiXiu, 15007, sid, false, Frame(15007, sid), Secrets); // an update tick: never recorded
            recorder.Heard(TaiXiu, 15006, sid, false, Frame(15006, sid), Secrets);
            recorder.Heard(TaiXiu, 15100, null, false, Frame(15100, sid), Secrets); // the jackpot event, after the result
        }

        var frames = Frames(recorder);
        // Jackpot rounds 1, 3, 5, 6, 7 (the cap); the ordinary round 2 (the first); not 4 (a second ordinary one), not 8 or 9.
        Assert.Equal([1L, 2, 3, 5, 6, 7], frames.Select(f => f.Sid ?? -f.Cmd).Where(s => s > 0).Distinct());
        Assert.Equal(6 * 3, frames.Count);
        Assert.Equal(5, frames.Count(f => f.Capture == "jackpot" && f.Cmd == 15005));
        Assert.Equal(["ordinary", "ordinary", "ordinary"], frames.Where(f => f.Frame.Contains("\"sid\":2", StringComparison.Ordinal)).Select(f => f.Capture));
        Assert.DoesNotContain(frames, f => f.Cmd == 15007);
    }

    [Fact]
    public void A_file_stops_at_its_byte_cap_said_once_and_another_game_s_file_goes_on()
    {
        var log = new HitHeardLog<HitFrameRecorder>(_clock);
        var recorder = new HitFrameRecorder(_directory, 1_000, _clock, log);
        var xocDia = HitGame.XocDia(1311, "https://hit.test");
        for (var sid = 1L; sid <= 5; sid++)
        {
            recorder.Heard(TaiXiu, 15005, sid, true, Frame(15005, sid, pad: 300), Secrets);
            recorder.Heard(TaiXiu, 15006, sid, false, Frame(15006, sid, pad: 300), Secrets);
        }

        recorder.Heard(xocDia, 14005, 1, true, Frame(14005, 1), Secrets);

        Assert.InRange(new FileInfo(recorder.PathOf(1310)).Length, 1, 1_000);
        Assert.Equal(1, log.Count("bytes reached"));
        Assert.Single(Frames(recorder, 1311));
    }

    [Fact]
    public void A_write_that_fails_is_said_and_ends_that_game_s_recording_and_never_throws()
    {
        File.WriteAllText(_directory, "a file where the directory should be");
        try
        {
            var log = new HitHeardLog<HitFrameRecorder>(_clock);
            var recorder = new HitFrameRecorder(_directory, _clock, log);

            recorder.Heard(TaiXiu, 15005, 1, true, Frame(15005, 1), Secrets);
            recorder.Heard(TaiXiu, 15006, 1, false, Frame(15006, 1), Secrets);

            Assert.Equal(1, log.Count("failed; recording ended", LogLevel.Warning));
        }
        finally
        {
            File.Delete(_directory);
        }
    }

    [Fact]
    public void A_connection_whose_token_or_account_id_cannot_be_read_records_nothing()
    {
        var log = new HitHeardLog<HitFrameRecorder>(_clock);
        var recorder = new HitFrameRecorder(_directory, _clock, log);

        recorder.Heard(TaiXiu, 15005, 1, true, Frame(15005, 1), new HitFrameSecrets(HitFrameSecrets.TokenOf("[1,\"MiniGame2\"]"), HitUpstream.AccountId));
        recorder.Heard(TaiXiu, 15006, 1, false, Frame(15006, 1), new HitFrameSecrets(HitUpstream.Token, null));
        recorder.Heard(TaiXiu, 15100, null, false, Frame(15100, 1), new HitFrameSecrets(HitUpstream.Token, ""));

        Assert.False(File.Exists(recorder.PathOf(1310)));
        Assert.Equal(1, log.Count("no token or account id to mask"));
        Assert.Equal(HitUpstream.Token, HitFrameSecrets.TokenOf(HitUpstream.AuthFrame));
    }

    [Fact]
    public async Task The_feed_hands_its_recorder_the_jackpot_round_s_frames_with_its_connection_s_secrets_masked()
    {
        await using var upstream = await FakeLiveUpstream.StartAsync(async (socket, ready, ct) =>
        {
            var sending = await HitUpstream.HandshakeAsync(socket, ct);
            ready();
            await FakeLiveUpstream.SendAsync(sending, socket, $$"""[5,{"cmd":15005,"sid":31,"iJp":true,"tFB":48000,"uid":"{{HitUpstream.AccountId}}"}]""", ct);
            await FakeLiveUpstream.SendAsync(sending, socket, """[5,{"cmd":15006,"sid":31,"d1":6,"d2":6,"d3":6,"iJp":true,"jpV":5000000}]""", ct);
            await FakeLiveUpstream.SendAsync(sending, socket, $$"""[5,{"cmd":15100,"jp":[{"u":"{{HitUpstream.AccountId}}","v":5000000}]}]""", ct);
            await HitUpstream.HoldAsync(socket, ct);
        });
        var recorder = new HitFrameRecorder(_directory, TimeProvider.System, new HitHeardLog<HitFrameRecorder>(TimeProvider.System));
        var feed = new HitFeedClient(new NoRounds(), SunwinProxy.From(null), TimeProvider.System, new HitHeardLog<HitFeedClient>(TimeProvider.System), recorder);
        using var stop = new CancellationTokenSource();
        var running = feed.RunAsync(TaiXiu, HitUpstream.Seeds(1310, upstream), stop.Token);
        try
        {
            for (var waited = 0; Frames(recorder).Count < 3; waited += 50)
            {
                Assert.True(waited < 10_000, $"{Frames(recorder).Count} frame(s) recorded in 10 s");
                await Task.Delay(50, Ct);
            }
        }
        finally
        {
            await stop.CancelAsync();
            await Task.WhenAny(running, Task.Delay(10_000, Ct));
        }

        var frames = Frames(recorder);
        Assert.Equal([15005, 15006, 15100], frames.Select(f => f.Cmd));
        Assert.All(frames, f => Assert.Equal("jackpot", f.Capture));
        Assert.DoesNotContain(HitUpstream.AccountId, File.ReadAllText(recorder.PathOf(1310)), StringComparison.Ordinal);
        Assert.Contains(HitFrameRecorder.MaskedAccount, frames[2].Frame, StringComparison.Ordinal);
    }

    private static string Frame(int cmd, long sid, int pad = 0) =>
        $$"""[5,{"cmd":{{cmd}},"sid":{{sid}},"pad":"{{new string('x', pad)}}"}]""";

    private static List<Written> Frames(HitFrameRecorder recorder, int game = 1310)
    {
        var path = recorder.PathOf(game);
        return File.Exists(path)
            ? [.. File.ReadAllLines(path).Select(line =>
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                return new Written(
                    root.GetProperty("cmd").GetInt32(),
                    root.GetProperty("sid").ValueKind == JsonValueKind.Number ? root.GetProperty("sid").GetInt64() : null,
                    root.GetProperty("capture").GetString()!,
                    root.GetProperty("frame").GetString()!);
            })]
            : [];
    }

    private sealed record Written(int Cmd, long? Sid, string Capture, string Frame);

    private sealed class NoRounds : ILiveRoundStore
    {
        public Task OpenAsync(
            int gameId, long sessionId, DateTimeOffset? betOpenAt, DateTimeOffset? betCloseAt, int? timeBet, bool isJackpot, string? dealerName,
            CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<LiveSettleOutcome> SettleAsync(
            int gameId, long sessionId, string resultRaw, string? resultJson, string? betTypeResult, string? jackpotRaw, bool isJackpot,
            DateTimeOffset resultAt, CancellationToken cancellationToken) =>
            Task.FromResult(new LiveSettleOutcome(LiveSettleResult.Settled, resultRaw));
    }
}
