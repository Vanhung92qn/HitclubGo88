using System.Globalization;
using System.Text;
using Net.Codecrete.QrCodeGenerator;

namespace Platform.Infrastructure.MoneyAdjustments;

/// <summary>
/// The QR the client's deposit screen shows for a bank (docs/THIET-KE-NAP-RUT.md §8; the owner, 2026-11-23: "tự tạo VietQR"): a STATIC
/// VietQR — the NAPAS 247 profile of the EMVCo merchant-presented QR that every Vietnamese banking app reads — naming the bank by its
/// NAPAS BIN and the account by its number, with no amount (the player types it after choosing the bank). Made in-process: no external QR
/// API, no host to add to a CSP.
/// </summary>
/// <remarks>
/// The client takes the image as base64 and draws it from <c>data:image/jpeg;base64,…</c> (NganHangTaoPhieuTopupView.ts:351-396) — the
/// browser decodes by the bytes' own signature, so a PNG is drawn too (the game site's CSP lists <c>data:</c> in img-src for it). The
/// sandbox's coins are virtual: the QR only looks like the real thing — but it IS the real format, so a real banking app scanning it
/// would name the account typed in the admin.
/// </remarks>
public static class VietQr
{
    /// <summary>The NAPAS 247 globally unique identifier (EMVCo tag 38, sub-tag 00).</summary>
    public const string NapasGuid = "A000000727";

    /// <summary>The service: a transfer to an account (sub-tag 02); <c>QRIBFTTC</c> would be to a card.</summary>
    public const string ToAccount = "QRIBFTTA";

    /// <summary>The longest account number a VietQR carries.</summary>
    public const int MostAccountDigits = 19;

    /// <summary>
    /// The VietQR string for <paramref name="bin"/> (six digits) and <paramref name="accountNumber"/> (digits only): tags in their
    /// standard order — 00 format, 01 point of initiation (11: static), 38 the beneficiary (NAPAS GUID, BIN + account, service), 53
    /// currency (704: VND), 58 country, 63 the CRC16 over everything before it, "6304" included.
    /// </summary>
    /// <exception cref="ArgumentException">A BIN that is not six digits, or an account number that is not 1..19 digits.</exception>
    public static string Payload(string bin, string accountNumber)
    {
        ArgumentNullException.ThrowIfNull(bin);
        ArgumentNullException.ThrowIfNull(accountNumber);
        if (bin.Length != 6 || !bin.All(char.IsAsciiDigit))
        {
            throw new ArgumentException("A NAPAS BIN is six digits.", nameof(bin));
        }

        if (accountNumber.Length is 0 or > MostAccountDigits || !accountNumber.All(char.IsAsciiDigit))
        {
            throw new ArgumentException($"An account number is 1 to {MostAccountDigits} digits.", nameof(accountNumber));
        }

        var beneficiary = Tag("00", bin) + Tag("01", accountNumber);
        var merchant = Tag("00", NapasGuid) + Tag("01", beneficiary) + Tag("02", ToAccount);
        var body = Tag("00", "01") + Tag("01", "11") + Tag("38", merchant) + Tag("53", "704") + Tag("58", "VN") + "6304";
        return body + Crc16(body).ToString("X4", CultureInfo.InvariantCulture);
    }

    /// <summary>The QR of <paramref name="payload"/> as a PNG: medium error correction, a four-module quiet zone, black on white.</summary>
    public static byte[] Png(string payload, int moduleSize = 8)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentOutOfRangeException.ThrowIfLessThan(moduleSize, 1);
        return QrCode.EncodeText(payload, QrCode.Ecc.Medium).ToPngBitmap(4, moduleSize, 0x000000, 0xffffff);
    }

    /// <summary>The deposit screen's <c>qrCodeImage</c>: the PNG of the bank's VietQR, base64 without a data: prefix (the client adds one).</summary>
    public static string Base64(string bin, string accountNumber) => Convert.ToBase64String(Png(Payload(bin, accountNumber)));

    /// <summary>CRC-16/CCITT-FALSE (polynomial 0x1021, initial 0xFFFF) over the ASCII bytes, as EMVCo's tag 63 asks.</summary>
    public static ushort Crc16(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        ushort crc = 0xFFFF;
        foreach (var b in Encoding.ASCII.GetBytes(text))
        {
            crc ^= (ushort)(b << 8);
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
            }
        }

        return crc;
    }

    // ID + two-digit length + value (EMVCo); every value here is under 100 characters.
    private static string Tag(string id, string value) =>
        id + value.Length.ToString("D2", CultureInfo.InvariantCulture) + value;
}
