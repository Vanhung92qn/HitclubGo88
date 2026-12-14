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

        var text = Shared(recorder.PathOf(1310));
        Assert.DoesNotContain(HitUpstream.Token, text, StringComparison.Ordinal);
        var written = Frames(recorder).Single();
        Assert.Equal(
            $$"""[5,{"cmd":15005,"sid":9,"iJp":true,"uid":"***account***","u":"***account***","at":"***token***","note":"x***token***y","n":{{HitUpstream.AccountId}}1,"tJpV":123456}]""",
            written.Frame);
        Assert.Equal(("jackpot", 15005, 9L), (written.Capture, written.Cmd, written.Sid));
    }

    /// <summary>
    /// Review of L2c part 2 by the portals' lead: a token the upstream writes back escaped (<c>\/</c> for <c>/</c>, <c>\u002B</c> for <c>+</c>, a
    /// letter as <c>\u0061</c>) is not the token's text in the raw frame — masking the raw text let it through. The frame is masked as it reads.
    /// </summary>
    [Fact]
    public void A_token_or_an_account_id_the_upstream_escapes_is_masked_as_it_reads_and_never_reaches_the_file()
    {
        const string Token = "ab/cd+ef==";
        var recorder = new HitFrameRecorder(_directory, _clock, new HitHeardLog<HitFrameRecorder>(_clock));
        const string Frame = """[5,{"cmd":15005,"sid":3,"iJp":true,"a":"ab\/cd+ef==","b":"\u0061b\/cd\u002Bef==","c":"x-ab\/cd\u002bef==-y","uid":"\u0038765432","ab\/cd+ef==":1}]""";

        recorder.Heard(TaiXiu, 15005, 3, isJackpot: true, Frame, new HitFrameSecrets(Token, HitUpstream.AccountId));

        var text = Shared(recorder.PathOf(1310));
        Assert.DoesNotContain("cd+ef", text, StringComparison.Ordinal);
        Assert.DoesNotContain("cd\\u002", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(HitUpstream.AccountId, text, StringComparison.Ordinal);
        Assert.Equal(
            """[5,{"cmd":15005,"sid":3,"iJp":true,"a":"***token***","b":"***token***","c":"x-***token***-y","uid":"***account***","***token***":1}]""",
            Frames(recorder).Single().Frame);
        Assert.False(HitFrameRecorder.HoldsSecret(Shared(recorder.PathOf(1310)).TrimEnd('\n'), Token, HitUpstream.AccountId));
    }

    /// <summary>
    /// The portals' lead, after review of the recorder fix: a frame that carries a URL with <c>?token=</c> holds the token URL-encoded
    /// (<c>%2F</c>, <c>%2B</c>, <c>%3D</c>); it is masked like the token itself, and the recording goes on.
    /// </summary>
    [Fact]
    public void A_token_a_url_in_the_frame_carries_encoded_is_masked_and_the_frame_written()
    {
        var recorder = new HitFrameRecorder(_directory, _clock, new HitHeardLog<HitFrameRecorder>(_clock));
        const string Frame = """[5,{"cmd":15005,"sid":3,"iJp":true,"u":"https://x/v?token=ab%2Fcd%2Bef%3D%3D&s=1","l":"?token=ab%2fcd%2bef%3d%3d"}]""";

        recorder.Heard(TaiXiu, 15005, 3, isJackpot: true, Frame, new HitFrameSecrets("ab/cd+ef==", HitUpstream.AccountId));

        Assert.Equal(
            """[5,{"cmd":15005,"sid":3,"iJp":true,"u":"https://x/v?token=***token***&s=1","l":"?token=***token***"}]""",
            Frames(recorder).Single().Frame);
        Assert.DoesNotContain("cd%2", Shared(recorder.PathOf(1310)), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("""{"frame":"[5,{\"a\":\"ab\\\/cd+ef==\"}]"}""")] // the frame's own escape of '/'
    [InlineData("""{"frame":"[5,{\"a\":\"ab\/cd\\u002Bef==\"}]"}""")] // the frame's own \u escape of '+'
    [InlineData("""{"frame":"[5,{\"ab\\u002Fcd+ef==\":1}]"}""")] // in a name of the frame
    [InlineData("""{"frame":"[5,{\"uid\":8765432}]"}""")] // the account id as a number of the frame
    [InlineData("""{"frame":"[5,{\"u\":\"\\u0038765432\"}]"}""")] // the account id escaped in a string of the frame
    [InlineData("""{"note":"ab\u002Fcd+ef==","frame":"[5]"}""")] // in a string of the line itself
    [InlineData("""{"frame":"[5]","x":"ab/cd+ef=="}""")] // raw
    [InlineData("""{"frame":"[5,{\"u\":\"https://x/?token=ab%2Fcd%2Bef%3D%3D\"}]"}""")] // URL-encoded, in a URL of the frame
    [InlineData("""{"frame":"[5]","x":"?token=ab%2fcd%2bef%3d%3d"}""")] // URL-encoded with lower-case hex digits, raw
    public void A_line_holding_a_secret_in_any_form_is_seen_to(string line) =>
        Assert.True(HitFrameRecorder.HoldsSecret(line, "ab/cd+ef==", HitUpstream.AccountId));

    [Theory]
    [InlineData("""{"frame":"[5,{\"a\":\"***token***\",\"uid\":\"***account***\",\"n\":87654321}]"}""")]
    [InlineData("""{"at":"2026-12-14T09:00:00+00:00","game":1310,"cmd":15005,"sid":9,"capture":"jackpot","frame":"[5,{\"a\":\"ab/cd\"}]"}""")]
    public void A_line_without_a_secret_is_not_taken_for_one(string line) =>
        Assert.False(HitFrameRecorder.HoldsSecret(line, "ab/cd+ef==", HitUpstream.AccountId));

    /// <summary>
    /// The last look before a write is what keeps a secret the masking missed off the disk: an account id the mask itself spells ("account", in
    /// "***account***") cannot be masked out, so nothing is written and the game's recording ends, said once.
    /// </summary>
    [Fact]
    public void A_secret_still_in_a_masked_frame_is_never_written_and_ends_that_games_recording()
    {
        var log = new HitHeardLog<HitFrameRecorder>(_clock);
        var recorder = new HitFrameRecorder(_directory, _clock, log);
        var secrets = new HitFrameSecrets(HitUpstream.Token, "account");

        recorder.Heard(TaiXiu, 15005, 1, true, """[5,{"cmd":15005,"sid":1,"u":"account"}]""", secrets);
        recorder.Heard(TaiXiu, 15006, 1, false, Frame(15006, 1), secrets);

        Assert.False(File.Exists(recorder.PathOf(1310)));
        Assert.Equal(1, log.Count("still in a masked frame", LogLevel.Warning));
    }

    /// <summary>
    /// The portals' lead, after review of the recorder fix: the file is checked where it lies before anyone takes it. When a captured round
    /// closes, the whole file is read back, and said with its count of lines and its size — what whoever takes it compares with <c>wc -l</c>.
    /// </summary>
    [Fact]
    public void A_captured_round_once_closed_has_its_whole_file_read_back_and_said_with_its_lines_and_size()
    {
        var log = new HitHeardLog<HitFrameRecorder>(_clock);
        var recorder = new HitFrameRecorder(_directory, _clock, log);
        recorder.Heard(TaiXiu, 15005, 1, true, Frame(15005, 1), Secrets);
        recorder.Heard(TaiXiu, 15006, 1, false, Frame(15006, 1), Secrets);
        recorder.Heard(TaiXiu, 15100, null, false, Frame(15100, 1), Secrets);
        Assert.Equal(0, log.Count("read back"));
        var size = new FileInfo(recorder.PathOf(1310)).Length;

        recorder.Heard(TaiXiu, 15005, 2, false, Frame(15005, 2), Secrets); // the next opening closes round 1

        Assert.Equal(1, log.Count($"3 lines, {size} bytes of {recorder.PathOf(1310)} read back, none holds a secret", LogLevel.Information));
        Assert.Equal(4, Frames(recorder).Count); // and the recording goes on
    }

    /// <summary>
    /// A secret on the disk however it got there (here: a line planted as a faulty write would leave it), even one of an earlier connection, is
    /// found by the read-back: said as a Warning that the file is not to be taken, and nothing more is written to it.
    /// </summary>
    [Fact]
    public void A_file_read_back_with_a_secret_of_any_connection_in_it_is_said_not_to_be_taken_and_its_recording_ends()
    {
        var log = new HitHeardLog<HitFrameRecorder>(_clock);
        var recorder = new HitFrameRecorder(_directory, _clock, log);
        var path = recorder.PathOf(1310);
        recorder.Heard(TaiXiu, 15005, 1, true, Frame(15005, 1), Secrets);
        File.AppendAllText(path, $$"""{"frame":"[5]","x":"{{HitUpstream.Token}}"}""" + "\n");
        var later = new HitFrameSecrets("zz/yy+xx==", HitUpstream.AccountId); // the feed connected again, with a new token
        recorder.Heard(TaiXiu, 15006, 1, false, Frame(15006, 1), later);

        recorder.Heard(TaiXiu, 15005, 2, true, Frame(15005, 2), later);
        recorder.Heard(TaiXiu, 15006, 2, false, Frame(15006, 2), later);

        Assert.Equal(1, log.Count($"line 2 of {path} holds a secret; recording ended, do not take the file", LogLevel.Warning));
        Assert.Equal(0, log.Count("none holds a secret"));
        Assert.Equal(3, Shared(path).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    /// <summary>A file that does not read back as the recorder's lines cannot be shown clean: said not to be taken, and its recording ends.</summary>
    [Fact]
    public void A_file_that_does_not_read_back_is_said_not_to_be_taken_and_its_recording_ends()
    {
        var log = new HitHeardLog<HitFrameRecorder>(_clock);
        var recorder = new HitFrameRecorder(_directory, _clock, log);
        var path = recorder.PathOf(1310);
        recorder.Heard(TaiXiu, 15005, 1, true, Frame(15005, 1), Secrets);
        File.AppendAllText(path, "not a line of the recorder\n");

        recorder.Heard(TaiXiu, 15005, 2, true, Frame(15005, 2), Secrets);

        Assert.Equal(1, log.Count($"{path} could not be read back; recording ended, do not take the file", LogLevel.Warning));
        Assert.Equal(2, Shared(path).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    /// <summary>Review of L2c part 2: <see cref="HitFrameRecorder.Heard"/> never throws into the feed, whatever the frame.</summary>
    [Fact]
    public void A_frame_that_cannot_be_masked_is_not_written_is_said_once_ends_that_games_recording_and_never_throws()
    {
        var log = new HitHeardLog<HitFrameRecorder>(_clock);
        var recorder = new HitFrameRecorder(_directory, _clock, log);
        var xocDia = HitGame.XocDia(1311, "https://hit.test");

        recorder.Heard(TaiXiu, 15005, 1, true, """[5,{"cmd":15005,"sid":1,"iJp":true""", Secrets);
        recorder.Heard(TaiXiu, 15006, 1, false, Frame(15006, 1), Secrets);
        recorder.Heard(xocDia, 14005, 1, true, Frame(14005, 1), Secrets);

        Assert.False(File.Exists(recorder.PathOf(1310)));
        Assert.Equal(1, log.Count("could not be masked", LogLevel.Warning));
        Assert.Single(Frames(recorder, 1311));
    }

    /// <summary>
    /// Review of L2c part 2: a jackpot-event frame names HITCLUB's own players. Every string in it and every number under a name ending in "id"
    /// (but <c>sid</c> and <c>gid</c>) is an alias, one value one alias; its names, its amounts and the round are kept. Other frames keep their
    /// strings (the dealer's name of an opening frame).
    /// </summary>
    [Fact]
    public void A_jackpot_event_frame_names_people_only_by_alias_and_keeps_its_shape_and_amounts()
    {
        var recorder = new HitFrameRecorder(_directory, _clock, new HitHeardLog<HitFrameRecorder>(_clock));

        recorder.Heard(TaiXiu, 15005, 7, true, """[5,{"cmd":15005,"sid":7,"iJp":true,"dlN":"Mai"}]""", Secrets);
        recorder.Heard(
            TaiXiu, 15100, null, false,
            """[5,{"cmd":15100,"sid":7,"gid":2,"jp":[{"u":"Tuấn Anh","uid":445566,"v":5000000},{"u":"Mai","userId":778899,"v":100},{"u":"Tuấn Anh","uid":445566,"v":7.5}],"msg":"Tuấn Anh nổ hũ","ok":true,"x":null}]""",
            Secrets);

        var frames = Frames(recorder);
        Assert.Equal("""[5,{"cmd":15005,"sid":7,"iJp":true,"dlN":"Mai"}]""", frames[0].Frame);
        Assert.Equal(
            """[5,{"cmd":15100,"sid":7,"gid":2,"jp":[{"u":"p1","uid":"p2","v":5000000},{"u":"p3","userId":"p4","v":100},{"u":"p1","uid":"p2","v":7.5}],"msg":"p5","ok":true,"x":null}]""",
            frames[1].Frame);
        Assert.DoesNotContain("Tuấn", Shared(recorder.PathOf(1310)), StringComparison.Ordinal);
        Assert.DoesNotContain("445566", Shared(recorder.PathOf(1310)), StringComparison.Ordinal);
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
        Assert.DoesNotContain(HitUpstream.AccountId, Shared(recorder.PathOf(1310)), StringComparison.Ordinal);
        Assert.Contains(HitFrameRecorder.MaskedAccount, frames[0].Frame, StringComparison.Ordinal);
        // The jackpot event names its winner by alias only: here the feed's own account, masked first.
        Assert.Equal("""[5,{"cmd":15100,"jp":[{"u":"p1","v":5000000}]}]""", frames[2].Frame);
    }

    private static string Frame(int cmd, long sid, int pad = 0) =>
        $$"""[5,{"cmd":{{cmd}},"sid":{{sid}},"pad":"{{new string('x', pad)}}"}]""";

    private static List<Written> Frames(HitFrameRecorder recorder, int game = 1310)
    {
        var path = recorder.PathOf(game);
        if (!File.Exists(path))
        {
            return [];
        }

        // Whole lines only: an append still under way is read at the next look.
        var text = Shared(path);
        return [.. text[..(text.LastIndexOf('\n') + 1)].Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line =>
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            return new Written(
                root.GetProperty("cmd").GetInt32(),
                root.GetProperty("sid").ValueKind == JsonValueKind.Number ? root.GetProperty("sid").GetInt64() : null,
                root.GetProperty("capture").GetString()!,
                root.GetProperty("frame").GetString()!);
        })];
    }

    /// <summary>
    /// A game's file as it stands, read while the feed may still be writing it: the read shares write access, as the recorder's append shares
    /// read access. A read that does not (File.ReadAllLines) made the recorder's next append fail on Windows — that game's recording ended and the
    /// test saw 2 frames of 3 — or failed itself (the test's flakiness, 2 runs in 4; not on Linux, where .NET does not enforce such sharing).
    /// </summary>
    private static string Shared(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd();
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
