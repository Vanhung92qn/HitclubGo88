using System.Text.Json;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu 100's remote FAQ images (docs/cong/go88/HOP-DONG-TAI-XIU.md §6; the "?" of TXController opens <c>taixiuBalance</c>): their
/// text lives in tools/faq-images/taixiu.json and is the operator's own popup, word for word and in its layout — the owner's choice of
/// 2026-12-26, by the screenshot they gave. It is NOT read against the server's rules: the jackpot pops when an operator asks
/// (docs/THIET-KE-HU.md §13.8) and the round pays by RoundRules. Here: the seven lines, their headings, marks and forms are those of that
/// popup, so nobody "corrects" one by the code. Every line's source and the lock: <see cref="FaqImagesTests"/>.
/// </summary>
public sealed class TaiXiuRulesImageTests
{
    private static readonly JsonElement Manifest = FaqImageFiles.Manifest("taixiu");

    [Fact]
    public void The_images_say_the_operators_popup_word_for_word()
    {
        var sections = Manifest.GetProperty("sections").EnumerateObject().ToList();
        var lines = sections.SelectMany(section => section.Value.GetProperty("lines").EnumerateArray().Select(line => (
            Label: section.Value.GetProperty("label").GetString()!,
            Form: line.TryGetProperty("kind", out var kind) ? kind.GetString()!
                : line.TryGetProperty("dice", out var dice) ? $"dice {dice.GetInt32()}"
                : "dot",
            Text: line.GetProperty("text").GetString()!))).ToList();

        Assert.Equal(
            [
                ("GIỚI THIỆU", "dot", "__Tài xỉu__ là game hot nhất hiện nay ở Việt Nam lẫn thế giới về luật chơi vô cùng đơn giản, dễ chơi dễ trúng."),
                ("GIỚI THIỆU", "dot", "Nhà cái có RTP cao nhất thị trường đến 99.5%. Người chơi chỉ cần lựa chọn đặt **Tài** hay **Xỉu** để chiến thắng."),
                ("CÁCH TÍNH NỔ HŨ", "lead", "Để tăng thêm phần kịch tính cho sân chơi, một phần lớn tiền phế sẽ cộng vào Hũ và Hũ chỉ nổ khi"),
                ("CÁCH TÍNH NỔ HŨ", "dice 1", "**1:1:1** và **tổng số lần cược** của cửa **Xỉu** chia hết cho **10** → Nổ hũ cửa **Xỉu**"),
                ("CÁCH TÍNH NỔ HŨ", "dice 6", "**6:6:6** và **tổng số lần cược** của cửa **Tài** chia hết cho **10** → Nổ hũ cửa **Tài**"),
                ("", "centre", "Tiền thắng hũ sẽ được chia theo tỷ lệ cược của người chơi"),
                ("", "fraction", "Tiền cược x Tiền hũ\nTổng tiền đặt"),
            ],
            lines);
        // Nothing in them is filled from the code.
        Assert.Empty(Manifest.GetProperty("numbers").EnumerateObject());
    }

    [Fact]
    public void Both_images_show_the_whole_popup_in_its_order()
    {
        var images = Manifest.GetProperty("images").EnumerateArray().ToList();

        Assert.Equal(["taixiu-rules-landscape", "taixiu-rules-portrait"], images.Select(i => i.GetProperty("name").GetString()));
        Assert.All(images, image =>
        {
            Assert.Equal("taixiuBalance", image.GetProperty("key").GetString());
            Assert.Equal(
                ["intro", "jackpot", "share"],
                image.GetProperty("zones").EnumerateArray().SelectMany(z => z.GetProperty("sections").EnumerateArray()).Select(s => s.GetString()));
        });
    }
}
