using Games.Aviator;
using Platform.Protocol.Aviator.SunPhung;

namespace Platform.GameHost.Games.Aviator.SunPhung;

/// <summary>The game on this host, Sun Phung: its gid and what its rounds are played under (docs/THIET-KE-AVIATOR.md §3, the owner's Q1-Q3).</summary>
internal static class AviatorSunPhungGame
{
    /// <summary>The client's gid (AviatorSunPhungWire.GameId), as the keyed services and the database's rows name it.</summary>
    public const short GameId = (short)AviatorSunPhungWire.GameId;

    /// <summary>Its options in production, its rules as <see cref="AviatorVersions"/> gives them.</summary>
    public static AviatorOptions Production { get; } = AviatorOptions.Of(GameId);

    /// <summary>The numbers a table pins the client's own counts to: no jackpot time for a version without a jackpot.</summary>
    public static AviatorSunPhungPace PaceOf(AviatorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new(
            options.Version.Curve.Speed,
            (long)options.Schedule.Rest.TotalMilliseconds,
            (long)options.Schedule.Betting.TotalMilliseconds,
            options.Version.Jackpot is { } jackpot ? (long)jackpot.Rest.TotalMilliseconds : 0);
    }
}

/// <summary>What a player reads in the floating words (ERROR_MESSAGE): the words the owner approved 2026-11-01 (docs/HOP-DONG-AVIATOR.md §9).</summary>
internal static class AviatorSunPhungMessages
{
    public const string BettingClosed = "Đã hết thời gian đặt cược";

    public const string NoFunds = "Số dư của bạn không đủ";

    public const string BadStake = "Mức cược không hợp lệ";

    public const string BadData = "Dữ liệu không hợp lệ";

    public const string NotFlying = "Phụng chưa bay";

    public const string Dead = "Phụng đã chết";

    public const string TooFast = "Thao tác quá nhanh, vui lòng thử lại.";

    public const string Busy = "Hệ thống đang bận, vui lòng thử lại.";

    public const string Voided = "Phiên bị huỷ, đã hoàn cược";

    public const string SessionEnded = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";
}
