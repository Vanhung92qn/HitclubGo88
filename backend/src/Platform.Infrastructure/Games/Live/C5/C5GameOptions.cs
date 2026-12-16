namespace Platform.Infrastructure.Games.Live.C5;

/// <summary>
/// One C5/TechPlay (StreamingTP) live table (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3, captured from the real client): its game id and the
/// Dealer video's <see cref="StreamName"/>/<see cref="GroupId"/> — lifted verbatim from that game's client config (e.g. Bầu Cua:
/// C5BCLConfig STREAM_NAME/GROUND_ID), which the page posts back when it asks a video ticket.
/// <para>
/// <see cref="HasLightning"/> (live-core-11): the table's Dealer names multipliers once a round's betting is locked and the game's rules pay
/// by them: the relay brings the round's result as '&lt;result&gt;|&lt;lightning&gt;' (Platform.Core.Live.LiveLightning), and the round is
/// never settled without one (<see cref="LiveRoundStore.CarriesLightning"/>).
/// </para>
/// </summary>
public sealed record C5GameOptions(int GameId, string Name, string StreamName, string GroupId, bool HasLightning = false)
{
    /// <summary>The C5 live tables in the lobby, each with the stream name and group id of its game's client config.</summary>
    public static IReadOnlyList<C5GameOptions> All { get; } =
    [
        new(323, "C5-BauCua", "XpjSI-h4o0U", "c639fc58-878b-414c-9ba3-9536088d430a"),
        new(321, "C5-XocDia", "XpjSI-YY2G2", "8a84663e-4778-4512-acb3-60f73cc66209"),
        new(322, "C5-Sicbo", "XpjSI-gzDej", "9cb5fda4-cd6c-4279-a9d6-eefa396b2d92"),
        new(327, "C5-TaiXiuJP", "XpjSI-yZJhd", "33d04293-6366-4534-bce4-2e0f4263667d"),
        new(320, "C5-RongHo", "XpjSI-HKkpS", "cf643c83-2132-4e7e-8a43-a9f9267ab3ad"),
        new(324, "C5-Baccarat", "XpjSI-G2lCE", "28859792-d423-45e9-ac2f-b4065415d93e"),
        // Baccarat Long Bảo (Đợt Live 2): its video from C5BCRLLB_Define.ts (STREAM_NAME, STREAM_GROUP_ID).
        new(328, "C5-BaccaratLongBao", "XpjSI-Tct8l", "7d6aab0a-8306-4449-9b81-276d8ed046dd"),
        // Roulette C5 (docs/THIET-KE-ROULETTE-C5.md §8.3): a lightning table — the Dealer names lucky numbers once a round is locked and
        // the rules pay by them (live-core-11).
        new(435, "C5-Roulette", "XpjSI-LixfJ", "76073bcb-65cb-492b-ac9c-4592c2ff95f5", HasLightning: true),
    ];
}
