using System.Globalization;
using Platform.Infrastructure.MoneyAdjustments;

namespace Platform.Ledger.Tests.MoneyAdjustments;

/// <summary>The deposit screen's VietQR (VietQr.cs): the EMVCo string and its PNG, made in-process — no database.</summary>
public sealed class VietQrTests
{
    /// <summary>The canonical CRC-16/CCITT-FALSE check value: the checksum of "123456789" is 0x29B1 — the algorithm EMVCo's tag 63 uses.</summary>
    [Fact]
    public void The_crc16_is_ccitt_false()
    {
        Assert.Equal(0x29B1, VietQr.Crc16("123456789"));
        Assert.Equal(0xFFFF, VietQr.Crc16("")); // the initial value, nothing consumed
    }

    /// <summary>The payload names the bank by its BIN and the account, static, with a checksum the reader re-computes over everything before it.</summary>
    [Fact]
    public void The_payload_is_a_static_vietqr_for_the_bank_and_account()
    {
        var payload = VietQr.Payload("970436", "1234567890");

        // The tags EMVCo and NAPAS 247 ask for: format 01, static 11, VND (704), VN, the beneficiary with the GUID, BIN and account.
        Assert.StartsWith("000201010211", payload, StringComparison.Ordinal);
        Assert.Contains("0010A00000072701", payload, StringComparison.Ordinal); // the GUID sub-tag
        Assert.Contains("0006970436", payload, StringComparison.Ordinal); // the BIN
        Assert.Contains("01101234567890", payload, StringComparison.Ordinal); // the account
        Assert.Contains("0208QRIBFTTA", payload, StringComparison.Ordinal); // service: a transfer to an account
        Assert.Contains("5303704", payload, StringComparison.Ordinal); // VND
        Assert.Contains("5802VN", payload, StringComparison.Ordinal);

        // The last four characters are the CRC over everything before them (tag 63, "6304" included).
        var crc = payload[^4..];
        Assert.Equal(VietQr.Crc16(payload[..^4]).ToString("X4", CultureInfo.InvariantCulture), crc);
        // No amount (EMVCo tag 54): the top-level tags are 00, 01, 38, 53, 58, 63 — a static QR the player types the amount into.
        Assert.DoesNotContain("54", TopLevelTagIds(payload));
    }

    // The two-digit id of each top-level tag, walking id + length + value.
    private static List<string> TopLevelTagIds(string payload)
    {
        var ids = new List<string>();
        for (var i = 0; i + 4 <= payload.Length;)
        {
            ids.Add(payload[i..(i + 2)]);
            var length = int.Parse(payload[(i + 2)..(i + 4)], CultureInfo.InvariantCulture);
            i += 4 + length;
        }

        return ids;
    }

    [Theory]
    [InlineData("97043", "1234567890")] // BIN too short
    [InlineData("9704361", "1234567890")] // BIN too long
    [InlineData("97043a", "1234567890")] // BIN not digits
    [InlineData("970436", "")] // no account
    [InlineData("970436", "12345678901234567890")] // account over 19 digits
    [InlineData("970436", "12ab")] // account not digits
    public void A_bad_bank_or_account_is_refused(string bin, string account) =>
        Assert.Throws<ArgumentException>(() => VietQr.Payload(bin, account));

    /// <summary>The image is a PNG (its base64 begins with the PNG signature) that decodes to more than a trivial file.</summary>
    [Fact]
    public void The_image_is_a_png_of_the_payload()
    {
        var base64 = VietQr.Base64("970422", "0399999999");
        Assert.StartsWith("iVBORw0KGgo", base64, StringComparison.Ordinal);
        var bytes = Convert.FromBase64String(base64);
        Assert.True(bytes.Length > 100, "a QR PNG is more than a few bytes");
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], bytes[..4]); // the PNG magic
    }
}
