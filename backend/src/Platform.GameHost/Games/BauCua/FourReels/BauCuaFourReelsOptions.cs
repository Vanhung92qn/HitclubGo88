using Games.BauCua;
using Platform.Protocol.BauCua.FourReels;

namespace Platform.GameHost.Games.BauCua.FourReels;

/// <summary>
/// What the generation-B Bầu Cua's rounds are played under (docs/cong/go88/HOP-DONG-BAU-CUA.md §0.1, §15; the lead, L-B6): game
/// 2012, the classic version's schedule (32 s), its least stake of 1.000 and its limit on each gate — and four reels, the mini
/// slot whose four alike pop the jackpot (<see cref="ReelLayout.Four"/>).
/// </summary>
internal static class BauCuaFourReelsOptions
{
    /// <summary>Game 2012: its rounds' game_id, and the key its own parts are registered under (<see cref="BauCuaHosting"/>).</summary>
    public const short GameId = (short)BauCuaFourReelsWire.GameId;

    /// <summary>
    /// Its virtual table's switches (<see cref="BauCuaBotOptions"/>), a section of its own: the compose file keeps <c>Enabled</c> alone
    /// (the owner, 2026-12-26); the rest is 2012's row of the bot settings (V981).
    /// </summary>
    public const string BotsSection = "BauCua:FourReels:Bots";

    public static BauCuaOptions Production { get; } = new(GameId, RoundSchedule.Default, 1_000, GateLimits.Default, ReelLayout.Four);

    /// <summary>
    /// What its guests say: lines its chat takes, the family's idle words but those that name Lộc Thú, and never one of the quick lines
    /// of the client's own popup (ChatInGamePopupBauCua.prefab; the same eighteen on both portals).
    /// </summary>
    public static BauCuaChatVoice ChatVoice { get; } = new(BauCuaFourReelsChatCommand.MaxLength, BauCuaChatVoice.Without("Lộc Thú"))
    {
        ClientLines =
        [
            "Thanh xuân chờ hũ nổ.", "Dễ ăn vcl.", "Im điii !!!", "Anh em cho xin cái lộc nào.", "Gấp mấy tay ra đảo luôn.", "Bỏ lại ra. Má nó !!!",
            "1 phát ăn luôn hũ, đm.", "Gà ăn cám nãy giờ.", "Nuôi con nào đây ae ?", "Hũ sắp nổ anh em vô tiền mạnh nào.", "Trúng không trượt phát nào",
            "Hôm nay đen quá!", "Đặt vui để ăn cái hũ thôi.", "Nuôi nãy giờ toàn tịt.", "Tôm, Cua hết ngon cmnr.", "Nhắm mắt đưa tay lại ăn.",
            "Nai ra đúng lúc kao bỏ.", "Cá dạo này phất nè.",
        ],
    };
}
