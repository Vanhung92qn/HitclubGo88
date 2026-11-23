using System.Globalization;

namespace Platform.Infrastructure.Lobby;

/// <summary>Short, readable amounts for the ticker and automatic news ("1,5 tỷ" / "500 triệu" / "20.000").</summary>
public static class LobbyMoney
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    public static string Brief(long amount)
    {
        if (amount >= 1_000_000_000)
        {
            return string.Format(Vietnamese, "{0:0.#} tỷ", amount / 100_000_000m / 10m);
        }

        if (amount >= 1_000_000)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0} triệu", amount / 1_000_000);
        }

        return amount.ToString("#,0", Vietnamese);
    }
}
