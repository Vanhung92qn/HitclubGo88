using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Tests;

/// <summary>
/// The 10000 of the generation-B lobby's keyed jackpots (docs/cong/THIET-KE-C5-DOI-B.md §2.12): <c>Js</c> empty and <c>JsKt</c> a string
/// (WSMiniGamesHandle.ts:151; LobbyViewController.updateSlotJackpot parses it itself). The amount travels inside that string, where the
/// codec's integer rule cannot see it: the sum is held to 0..2^53 − 1 where it is read (CLAUDE.md §3.2 rule 13).
/// </summary>
public sealed class LobbyKeyedJackpotTests
{
    /// <summary>A quote inside a JSON string as the wire's encoder writes it (JavaScriptEncoder.Default).</summary>
    private const string Q = @"\u0022";

    [Fact]
    public void Keyed_jackpots_go_in_a_10000_whose_js_is_empty_their_tiles_and_keys_in_a_string()
    {
        var frame = SlotFrames.LobbyKeyedJackpots(
        [
            new LobbyKeyedJackpot("lctp_baccarat_77778", "BCR_BIGWIN_JP_GRAND", 9_007_199_254_740_991),
            new LobbyKeyedJackpot("lctp_baccarat_77778", "BCR_BIGWIN_JP_MINOR", 0),
            new LobbyKeyedJackpot("ktf_1999", "TPDD1999_JP_GRAND", 5),
        ]);

        Assert.Equal(
            $$$"""[5,{"cmd":10000,"Js":[],"JsKt":"{{{{Q}}}lctp_baccarat_77778{{{Q}}}:{{{{Q}}}BCR_BIGWIN_JP_GRAND{{{Q}}}:9007199254740991,{{{Q}}}BCR_BIGWIN_JP_MINOR{{{Q}}}:0},{{{Q}}}ktf_1999{{{Q}}}:{{{{Q}}}TPDD1999_JP_GRAND{{{Q}}}:5}}"}]""",
            Encoding.UTF8.GetString(WireCodec.EncodeJson(frame)));
        var text = JsonNode.Parse(WireCodec.EncodeJson(frame))![1]!["JsKt"]!.GetValue<string>();
        Assert.DoesNotContain('\\', text);
        Assert.Equal(9_007_199_254_740_991, JsonNode.Parse(text)!["lctp_baccarat_77778"]!["BCR_BIGWIN_JP_GRAND"]!.GetValue<long>());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(9_007_199_254_740_992)]
    [InlineData(long.MaxValue)]
    public void A_sum_the_client_cannot_hold_exactly_is_refused_where_it_is_read(long amount) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new LobbyKeyedJackpot("lctp_baccarat_77778", "BCR_BIGWIN_JP_GRAND", amount));
}
