using System.Text.Json;
using Platform.GameHost.Games.Volta;
using Platform.GameHost.Games.Volta.Classic;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Tests.Volta;

/// <summary>
/// The 313 match on each wire (docs/cong/THIET-KE-VOLTA-DOI-B.md §2, W4, §8.1 câu 3; step V2), read back as the pages read it. Generation B:
/// the MD5 (field 29) on every frame, the result code (30) only once the round mirror holds the winner — never while the feed alone has it —,
/// and playing (1) once the match has started and has its clip, or 10 s after its start without one. Sunwin: neither 29 nor 30, playing from
/// the start, the match byte for byte as before.
/// </summary>
public sealed class VoltaClassicSimmsJsonFramesTests
{
    private const string Md5 = "6ad3c6baccc2cd9c4bdf6206cd7c918c";
    private const string Code = "Iq_{0,1}_zq";
    private const string Clip = "https://clip.example/1.m3u8";
    private static readonly DateTimeOffset Start = new(2026, 11, 18, 3, 12, 45, TimeSpan.Zero);
    private static readonly VoltaClassicSimmsJsonWire GenerationB = new VoltaClassicSimmsJsonWire(null!);
    private static readonly VoltaClassicSunwinWire Sunwin = new VoltaClassicSunwinWire(null!);

    /// <summary>The match the board shows from the feed's row and the mirror: decided once the mirror's round holds its result (Away won).</summary>
    private static VoltaMatchShown Shown(string? hash = Md5, string? code = null, string? clip = Clip, bool decided = false)
    {
        var row = new VoltaMatchRow(313, 406258, "Portugal", "England", Start, decided ? Start.AddSeconds(37) : null, null, null, clip, hash, code,
            null, Start.AddSeconds(-35));
        var dealer = new LiveDealerRound(406258, decided, Start, null, decided ? "Portugal\tEngland\t0\t1" : null, null, Start.AddSeconds(-35));
        var table = new LiveTableRead(313, dealer, null, new Dictionary<short, long>(), 0, new Dictionary<short, int>());
        return VoltaMatches.Current([row], table, [], VoltaSideTotals.None, TimeSpan.FromSeconds(2))!;
    }

    private static JsonElement Read(IVoltaClassicWire wire, VoltaMatchShown match, DateTimeOffset now)
    {
        using var frame = JsonDocument.Parse(wire.MatchOf(match, now).ToJsonString());
        return frame.RootElement.Clone();
    }

    [Fact]
    public void A_generation_b_match_carries_its_md5_on_every_frame_and_its_result_code_only_once_the_mirror_holds_the_winner()
    {
        var at = Start.AddSeconds(40);

        var coming = Read(GenerationB, Shown(), at);
        Assert.Equal(Md5, coming.GetProperty("29").GetString());
        Assert.False(coming.TryGetProperty("30", out _));
        Assert.False(coming.TryGetProperty("25", out _));

        // No MD5 from the feed yet: the field is there, empty — a page without it throws.
        Assert.Equal("", Read(GenerationB, Shown(hash: null), at).GetProperty("29").GetString());

        // The feed wrote the code, the mirror has no result yet: the code is not told — it would tell the result before the money closed on it.
        var codeOnly = Read(GenerationB, Shown(code: Code), at);
        Assert.Equal(Md5, codeOnly.GetProperty("29").GetString());
        Assert.False(codeOnly.TryGetProperty("30", out _));
        Assert.False(codeOnly.TryGetProperty("25", out _));

        // The mirror holds the winner: the winner, the finish and the code together, the MD5 still there.
        var decided = Read(GenerationB, Shown(code: Code, decided: true), at);
        Assert.Equal(2, decided.GetProperty("25").GetInt32());
        Assert.Equal("2026-11-18T03:13:22Z", decided.GetProperty("28").GetString());
        Assert.Equal(Code, decided.GetProperty("30").GetString());
        Assert.Equal(Md5, decided.GetProperty("29").GetString());

        // Decided but no code from the feed (none, or empty): no field 30 — the page waits for it rather than read an empty code.
        Assert.False(Read(GenerationB, Shown(code: null, decided: true), at).TryGetProperty("30", out _));
        Assert.False(Read(GenerationB, Shown(code: "", decided: true), at).TryGetProperty("30", out _));
    }

    [Fact]
    public void A_generation_b_match_is_told_playing_once_its_clip_came_or_ten_seconds_after_its_start()
    {
        // With its clip: from its start, not a tick before.
        Assert.False(Read(GenerationB, Shown(), Start.AddTicks(-1)).GetProperty("1").GetBoolean());
        Assert.True(Read(GenerationB, Shown(), Start).GetProperty("1").GetBoolean());

        // The clip comes at +3 s: not playing at +2 s without it, playing at +3 s with it.
        Assert.False(Read(GenerationB, Shown(clip: null), Start.AddSeconds(2)).GetProperty("1").GetBoolean());
        Assert.True(Read(GenerationB, Shown(), Start.AddSeconds(3)).GetProperty("1").GetBoolean());

        // No clip at all: playing 10 s after the start, not a tick before (an empty link is none).
        Assert.False(Read(GenerationB, Shown(clip: null), Start.AddSeconds(10).AddTicks(-1)).GetProperty("1").GetBoolean());
        Assert.False(Read(GenerationB, Shown(clip: ""), Start.AddSeconds(10).AddTicks(-1)).GetProperty("1").GetBoolean());
        Assert.True(Read(GenerationB, Shown(clip: null), Start.AddSeconds(10)).GetProperty("1").GetBoolean());
        Assert.Equal(TimeSpan.FromSeconds(10), VoltaClassicSimmsJsonFrames.ClipWait);
    }

    [Fact]
    public void Sunwins_match_carries_neither_the_md5_nor_the_result_code_and_plays_from_its_start_clip_or_not()
    {
        var decided = Shown(code: Code, decided: true);
        var told = Read(Sunwin, decided, Start.AddSeconds(40));
        Assert.Equal(2, told.GetProperty("25").GetInt32());
        Assert.False(told.TryGetProperty("29", out _));
        Assert.False(told.TryGetProperty("30", out _));
        Assert.Equal(VoltaClassicFrames.Match(decided, Start.AddSeconds(40)).ToJsonString(), Sunwin.MatchOf(decided, Start.AddSeconds(40)).ToJsonString());

        Assert.True(Read(Sunwin, Shown(clip: null), Start).GetProperty("1").GetBoolean());
        Assert.False(Read(Sunwin, Shown(), Start.AddTicks(-1)).GetProperty("1").GetBoolean());
    }
}
