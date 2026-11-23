using Platform.Infrastructure.Lobby;

namespace Platform.GameHost.Tests;

/// <summary>
/// The lobby ticker's one rule for a line (News &amp; Mail lane, "Notify"; the owner, 2026-11-23: announcements only): DOMAIN.COM becomes the
/// site's host upper-case, a line that cannot be shown — empty, not plain text, too long as written or as shown, naming a domain there is
/// not — is left out, and the order and the cap of 10 hold.
/// </summary>
public sealed class LobbyTickerLinesTests
{
    [Fact]
    public void The_domain_is_the_public_origins_host_upper_case_through_the_one_parser()
    {
        Assert.Equal("VARDER4.ONLINE", LobbyTickerLines.DomainOf("https://varder4.online"));
        Assert.Equal("EXAMPLE.COM", LobbyTickerLines.DomainOf("https://example.com:8443")); // the host, never the port
        Assert.Null(LobbyTickerLines.DomainOf(null));
        Assert.Null(LobbyTickerLines.DomainOf(""));
        // Set but malformed: the host refuses to start, as the Api does — never a ticker that prints a half domain.
        Assert.Throws<InvalidOperationException>(() => LobbyTickerLines.DomainOf("https://varder4.online/"));
    }

    [Fact]
    public void Domain_com_in_any_case_becomes_the_domain_and_a_line_without_it_is_as_written()
    {
        Assert.Equal("Xu ảo, bảo mật tối đa tại VARDER4.ONLINE", LobbyTickerLines.Render("Xu ảo, bảo mật tối đa tại DOMAIN.COM", "VARDER4.ONLINE"));
        Assert.Equal("Xem bóng đá tại VARDER4.ONLINE nhé", LobbyTickerLines.Render("Xem bóng đá tại domain.com nhé", "VARDER4.ONLINE"));
        Assert.Equal("Chào mừng!", LobbyTickerLines.Render("Chào mừng!", null));
        Assert.Null(LobbyTickerLines.Render("Tại DOMAIN.COM", null)); // never "DOMAIN.COM" printed to a player
    }

    [Fact]
    public void A_line_that_cannot_be_shown_says_why()
    {
        Assert.Equal("empty", LobbyTickerLines.RefusalOf("", "A.VN"));
        Assert.Equal("not_plain", LobbyTickerLines.RefusalOf("Chúc may mắn \U0001F600", "A.VN")); // an emoji: outside the BMP
        Assert.Equal("not_plain", LobbyTickerLines.RefusalOf("hai\ndòng", "A.VN"));
        Assert.Equal("too_long", LobbyTickerLines.RefusalOf(new string('x', 101), "A.VN"));
        // 95 characters with the token fit as written, but not once a 19-character domain replaces its 10.
        var line = new string('x', 85) + "DOMAIN.COM";
        Assert.Null(LobbyTickerLines.RefusalOf(line, "A.VN"));
        Assert.Equal("too_long", LobbyTickerLines.RefusalOf(line, "MOTTENMIENRATDAI.VN"));
        Assert.Equal("no_domain", LobbyTickerLines.RefusalOf("Tại DOMAIN.COM", null));
        Assert.Null(LobbyTickerLines.RefusalOf("Trải nghiệm và xem trực tiếp bóng đá tại DOMAIN.COM", "VARDER4.ONLINE"));
    }

    [Fact]
    public void The_lines_keep_their_order_leave_out_what_cannot_be_shown_and_stop_at_ten()
    {
        var shown = LobbyTickerLines.Build(["  một tại DOMAIN.COM ", "hai \U0001F600", "ba"], "A.VN");
        Assert.Equal(["một tại A.VN", "ba"], shown);

        Assert.Equal(["ba"], LobbyTickerLines.Build(["một tại DOMAIN.COM", "ba"], null)); // no domain: only the line not naming it

        var many = Enumerable.Range(1, 15).Select(i => $"câu {i}").ToArray();
        Assert.Equal(many.Take(LobbyTickerLines.MostLines), LobbyTickerLines.Build(many, null));
        Assert.Empty(LobbyTickerLines.Build([], "A.VN"));
    }
}
