using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Lobby;

namespace Platform.Identity.Tests;

/// <summary>
/// The banners' pure rules (V530; the owner 2026-11-27): a picture is read from its own bytes; every click the page offers is built into a
/// command the client (<see cref="BannerClient"/>, BannerView.ts ported line by line) reads as meant — the client's length traps included;
/// a picture's file name names one banner and no other path; a link is https, a host and printable ASCII.
/// </summary>
public sealed class BannerRulesTests
{
    private static readonly byte[] Hash = Convert.FromHexString("0123456789abcdef0011223344556677889900aabbccddeeff00112233445566");

    [Fact]
    public void Each_click_the_page_offers_lands_in_its_branch_of_the_client()
    {
        Assert.Equal(new BannerClient.Click("openurl", "https://cskh.example.com/chat?a=1&b=*"), Click(BannerAction.Link, "https://cskh.example.com/chat?a=1&b=*"));
        Assert.Equal(new BannerClient.Click("game", Number: 8), Click(BannerAction.Game, game: 8));
        Assert.Equal(new BannerClient.Click("game", Number: 1), Click(BannerAction.Game, game: 1));
        Assert.Equal(new BannerClient.Click("game", Number: 99), Click(BannerAction.Game, game: 99));
        Assert.Equal(new BannerClient.Click("slot", Number: 100), Click(BannerAction.Game, game: 100));
        Assert.Equal(new BannerClient.Click("slot", Number: 422), Click(BannerAction.Game, game: 422));
        Assert.Equal(new BannerClient.Click("slot", Number: 999), Click(BannerAction.Game, game: 999));
        Assert.Equal(new BannerClient.Click("deposit"), Click(BannerAction.Deposit));
        Assert.Equal(new BannerClient.Click("cashout"), Click(BannerAction.Withdrawal));
        Assert.Equal(new BannerClient.Click("activate"), Click(BannerAction.PhoneActivation));

        // "Nothing" sends no command: the sprite is named by the picture's file name, which no branch reads, whatever the id and hash.
        foreach (var id in new long[] { 1, 42, 9_999_999_999 })
        {
            foreach (var type in new[] { BannerImageType.Png, BannerImageType.Jpeg })
            {
                var image = "https://lab.example/api100/gameapi/public/banner/" + BannerCommands.FileNameOf(id, Hash, type, BannerAction.Nothing);
                Assert.Equal(new BannerClient.Click("nothing"), BannerClient.Of(BannerClient.NameOf(image, BannerCommands.CommandOf(BannerAction.Nothing, null, null))));
            }
        }
    }

    [Fact]
    public void The_client_reads_the_short_spellings_another_way_which_is_why_they_are_never_sent()
    {
        // The reasons behind Withdrawal and the game's trailing "_" (BannerView.ts:134-138, 151-154, 165-169): written in the shorter
        // spelling, the withdrawal opens the DEPOSIT and the game is game 0. Dropping the "_" from BannerCommands turns the test above RED.
        Assert.Equal(new BannerClient.Click("deposit"), BannerClient.Of("banner_cashout"));
        Assert.Equal(new BannerClient.Click("game", Number: 0), BannerClient.Of("banner_game_08"));
        Assert.Equal("banner_cashout_", BannerCommands.Withdrawal);
        Assert.Equal("banner_game_08_", BannerCommands.CommandOf(BannerAction.Game, null, 8));
        Assert.Equal("banner_slot_204", BannerCommands.CommandOf(BannerAction.Game, null, 204));
    }

    [Fact]
    public void Only_the_phone_activation_picture_is_one_the_client_drops_and_only_for_whom_it_says()
    {
        var activate = "https://lab.example/api100/gameapi/public/banner/" + BannerCommands.FileNameOf(7, Hash, BannerImageType.Png, BannerAction.PhoneActivation);
        Assert.StartsWith("banner_activate-7-0123456789abcdef.png", activate[(activate.LastIndexOf('/') + 1)..], StringComparison.Ordinal);
        Assert.True(BannerClient.Drops(activate, "84912345678", 0));
        Assert.True(BannerClient.Drops(activate, "", 100_001));
        Assert.False(BannerClient.Drops(activate, "", 100_000));

        foreach (var action in new[] { BannerAction.Nothing, BannerAction.Link, BannerAction.Game, BannerAction.Deposit, BannerAction.Withdrawal })
        {
            var image = "https://lab.example/api100/gameapi/public/banner/" + BannerCommands.FileNameOf(7, Hash, BannerImageType.Jpeg, action);
            Assert.False(BannerClient.Drops(image, "84912345678", 10_000_000_000));
        }
    }

    [Fact]
    public void A_file_name_names_one_banner_and_nothing_else()
    {
        Assert.Equal((7L, "0123456789abcdef", BannerImageType.Png), BannerCommands.ReadFileName("7-0123456789abcdef.png"));
        Assert.Equal((7L, "0123456789abcdef", BannerImageType.Jpeg), BannerCommands.ReadFileName("banner_activate-7-0123456789abcdef.jpg"));
        Assert.Equal((12L, "0123456789abcdef", BannerImageType.Png), BannerCommands.ReadFileName(BannerCommands.FileNameOf(12, Hash, BannerImageType.Png, BannerAction.Game)));

        foreach (var name in new[]
                 {
                     "", "7.png", "0-0123456789abcdef.png", "07-0123456789abcdef.png", "-7-0123456789abcdef.png", "7-0123456789ABCDEF.png",
                     "7-0123456789abcde.png", "7-0123456789abcdef0.png", "7-0123456789abcdef.gif", "7-0123456789abcdef.png\n",
                     "7-0123456789abcdef.png.png", "../7-0123456789abcdef.png", "banner_cashout-7-0123456789abcdef.png", "99999999999999999999-0123456789abcdef.png",
                 })
        {
            Assert.Null(BannerCommands.ReadFileName(name));
        }
    }

    [Fact]
    public void A_link_is_https_a_host_and_printable_ascii_as_the_table_says()
    {
        foreach (var link in new[] { "https://a.vn", "https://chat.example.com:8443/x?y=1#z", "https://example.com/" + new string('a', 480) })
        {
            Assert.Null(BannerCommands.LinkRefusal(link));
        }

        Assert.Equal("too_long", BannerCommands.LinkRefusal("https://example.com/" + new string('a', 481)));
        // The table's regular expression ends at the very end: .NET's $ would let a final new line through.
        foreach (var link in new[] { "http://a.vn", "https://", "https://a.vn\n", "https://a b.vn", "https://a.vn/ x", "https://ví-dụ.vn", "javascript:alert(1)", "HTTPS://a.vn" })
        {
            Assert.Equal("not_https", BannerCommands.LinkRefusal(link));
        }

        Assert.Throws<ArgumentException>(() => BannerCommands.CommandOf(BannerAction.Link, "http://a.vn", null));
        Assert.Throws<ArgumentException>(() => BannerCommands.CommandOf(BannerAction.Game, null, 1000));
        Assert.Throws<ArgumentException>(() => BannerCommands.CommandOf(BannerAction.Game, null, 0));
    }

    [Fact]
    public void A_picture_is_read_from_its_own_bytes()
    {
        Assert.Equal((new BannerPicture(BannerImageType.Png, 516, 846), (string?)null), BannerImages.Read(BannerPictures.Png(516, 846)));
        Assert.Equal((new BannerPicture(BannerImageType.Jpeg, 516, 846), (string?)null), BannerImages.Read(BannerPictures.Jpeg(516, 846)));
        Assert.Equal((new BannerPicture(BannerImageType.Jpeg, 2048, 100), (string?)null), BannerImages.Read(BannerPictures.Jpeg(2048, 100, progressive: true)));

        Assert.Equal("empty", BannerImages.Read([]).Refusal);
        Assert.Equal("not_an_image", BannerImages.Read("<html><script>"u8).Refusal);
        Assert.Equal("not_an_image", BannerImages.Read("GIF89a"u8).Refusal);
        Assert.Equal("unreadable", BannerImages.Read(BannerPictures.Png(516, 846).AsSpan(0, 20)).Refusal);
        Assert.Equal("unreadable", BannerImages.Read([0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x02]).Refusal); // the scan before any frame header
        Assert.Equal("bad_size", BannerImages.Read(BannerPictures.Png(99, 846)).Refusal);
        Assert.Equal("bad_size", BannerImages.Read(BannerPictures.Jpeg(516, 2049)).Refusal);

        var big = new byte[BannerImages.MostBytes + 1];
        BannerPictures.Png(516, 846).CopyTo(big, 0);
        Assert.Equal("too_large", BannerImages.Read(big).Refusal);
    }

    [Fact]
    public void The_page_warns_off_the_frames_proportions_past_three_percent()
    {
        Assert.False(BannerImages.IsOffFrame(253, 399)); // Hitclub's own frame
        Assert.False(BannerImages.IsOffFrame(254, 396)); // Go88's
        Assert.False(BannerImages.IsOffFrame(BannerImages.SuggestedWidth, BannerImages.SuggestedHeight));
        Assert.False(BannerImages.IsOffFrame(493, 794)); // 2.95 % narrower
        Assert.True(BannerImages.IsOffFrame(492, 794));  // 3.15 % narrower
        Assert.False(BannerImages.IsOffFrame(523, 794)); // 2.95 % wider
        Assert.True(BannerImages.IsOffFrame(524, 794));  // 3.15 % wider
        Assert.True(BannerImages.IsOffFrame(258, 423));  // Sunwin's frame, 4.7 % narrower
        Assert.True(BannerImages.IsOffFrame(794, 508));
    }

    private static BannerClient.Click Click(BannerAction action, string? link = null, int? game = null)
    {
        var image = "https://lab.example/api100/gameapi/public/banner/" + BannerCommands.FileNameOf(3, Hash, BannerImageType.Png, action);
        return BannerClient.Of(BannerClient.NameOf(image, BannerCommands.CommandOf(action, link, game)));
    }
}
