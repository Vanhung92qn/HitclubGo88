using Microsoft.AspNetCore.Http;
using Platform.GameHost.Games.Volta;
using Platform.GameHost.Games.Volta.Classic;
using Platform.Infrastructure.Games.Live;

namespace Platform.GameHost.Tests.Volta;

/// <summary>
/// The 313 page's two wires (docs/cong/THIET-KE-VOLTA-DOI-B.md §5 W2, step V1): an answer the host cannot give now is Sunwin's 503 — the page
/// logs in again 10 s later — and generation B's 500 — its page says "an error" and stays, where a 503 would send it to the lobby as the game's
/// maintenance. And the query the provider's player page is sent: the page's, as it wrote it, but its token.
/// </summary>
public sealed class VoltaClassicWireTests
{
    [Fact]
    public void An_answer_not_given_now_is_sunwins_503_and_generation_bs_500()
    {
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, new VoltaClassicSunwinWire(new LiveAgentTickets(null!, TimeProvider.System)).UnreadStatus);
        Assert.Equal(StatusCodes.Status500InternalServerError, new VoltaClassicSimmsJsonWire(null!).UnreadStatus);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("?link=x&sound=on&skip=3", "?link=x&sound=on&skip=3")]
    [InlineData("?link=https%3A%2F%2Fclip.example%2F1.m3u8&token=sg_abc&skip=&sound=on", "?link=https%3A%2F%2Fclip.example%2F1.m3u8&skip=&sound=on")]
    [InlineData("?token=sg_abc", "")]
    [InlineData("?Token=a&TOKEN=b&t%6Fken=c&token&token=", "")]
    [InlineData("?tokens=a&my_token=b&link=x", "?tokens=a&my_token=b&link=x")]
    [InlineData("?link=x&&token=a&", "?link=x&&")]
    [InlineData("?link=token%3Dabc", "?link=token%3Dabc")]
    public void The_player_page_is_sent_the_page_s_query_but_its_token(string query, string sent) =>
        Assert.Equal(sent, VoltaPages.ForwardedQuery(query.Length == 0 ? QueryString.Empty : new QueryString(query)));
}
