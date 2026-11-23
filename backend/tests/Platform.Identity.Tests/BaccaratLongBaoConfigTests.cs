using System.Text;
using System.Text.Json;
using Platform.Api.Live;
using Platform.Infrastructure.Games.Baccarat.LongBao;
using Platform.Infrastructure.Games.Live.Shell;

namespace Platform.Identity.Tests;

/// <summary>
/// The CONFIG of Baccarat Long Bảo's bundle as the Api answers it (docs/THIET-KE-BACCARAT-LONG-BAO.md §8.1): through atob whole, every key its
/// <c>parseConfig</c> reads (r001/C5_Initor2.ts:48-60 — its own <c>c5_bacclivelongbao_</c> names) spelled as it reads it, the two REST URLs the
/// page builds from <c>sub_api_domain</c> (r001/C5BCRLLB_Define.ts:172-174, 188-190) exactly the core's — and the ratios it will print exactly
/// the ones paid, not the bundle's own default (Baccarat Live's Tie 10, pairs 13).
/// </summary>
public sealed class BaccaratLongBaoConfigTests
{
    [Fact]
    public void The_bundles_config_comes_through_atob_whole_with_every_key_the_page_reads_and_the_ratios_paid()
    {
        var urls = LiveEndpoints.UrlsOn(Platform.Infrastructure.Hosting.PublicOrigin.Parse("https://lab.example"));

        var configs = LiveEndpoints.ConfigsOf(new C5BundleCatalog(), urls);

        var bytes = Convert.FromBase64String(configs["c5_baccaratlongbao"]);
        Assert.All(bytes, b => Assert.True(b < 0x80, "every byte of the CONFIG is ASCII"));
        using var config = JsonDocument.Parse(Encoding.Latin1.GetString(bytes));
        var keys = config.RootElement;
        Assert.Equal(
            ["api_domain", "c5_bacclivelongbao_chat_ws_url", "c5_bacclivelongbao_stream_token_api_url", "c5_bacclivelongbao_ws_url", "entries_ratio", "sport_domain", "sub_api_domain"],
            keys.EnumerateObject().Select(key => key.Name).Order(StringComparer.Ordinal));
        Assert.Equal("wss://lab.example/ws/c5-live", keys.GetProperty("c5_bacclivelongbao_ws_url").GetString());
        Assert.Equal("wss://lab.example/ws/c5-chat", keys.GetProperty("c5_bacclivelongbao_chat_ws_url").GetString());
        Assert.Equal("https://lab.example/", keys.GetProperty("api_domain").GetString());
        Assert.Equal("https://lab.example/gw/live/sport/", keys.GetProperty("sport_domain").GetString());
        Assert.Equal("https://lab.example/gw/live/c5/stream-token", keys.GetProperty("c5_bacclivelongbao_stream_token_api_url").GetString());

        // The page's own builders on what it is given: the core's balance and ranking, exactly.
        var sub = keys.GetProperty("sub_api_domain").GetString();
        Assert.Equal(urls.RefreshMoney, sub + "gameapi/public/user/refresh-money");
        Assert.Equal(urls.Ranking + "328", sub + "gameapi/public/ranking?gameId=" + 328);

        // "1:" + N on the boxes: the stake included, as the rules pay (the rules image: Hoà 1 ăn 9, đôi 1 ăn 12).
        Assert.Equal("""{"player":2,"banker":1.95,"tie":9,"player_pair":12,"banker_pair":12}""", keys.GetProperty("entries_ratio").GetRawText());
        Assert.Equal("c5_baccaratlongbao", BaccaratLongBaoConfig.Bundle);
    }
}
