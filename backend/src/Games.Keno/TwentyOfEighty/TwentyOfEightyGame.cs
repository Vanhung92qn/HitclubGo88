namespace Games.Keno.TwentyOfEighty;

/// <summary>
/// Keno 2415, the generation-B clients' Keno (CLAUDE.md, a game's family and its versions: <c>TwentyOfEighty</c>;
/// docs/cong/go88/HOP-DONG-KENO.md): its rows' game_id, the key its own parts are registered under. The clients call it gid 129873 (lobby
/// tile <c>vgkn_1003</c>); the platform's id is 2415 (the lead's, 2026-12-16: 2000 + 415). One table plays: Quick Keno 1 (A22).
/// </summary>
public static class TwentyOfEightyGame
{
    /// <summary>The game's canonical id: its row in game.lease and game.game_switch (V690).</summary>
    public const short GameId = 2415;

    /// <summary>The table that plays: the client's table id 1, "Quick Keno 1" (T126/PopupKetQuaKeno.ts:123-151).</summary>
    public const short TableId = 1;

    /// <summary>What the client shows the table as, in the chat line of a bet (docs/cong/go88/HOP-DONG-KENO.md §6).</summary>
    public const string TableName = "Quick Keno 1";
}

/// <summary>
/// A round's rhythm, from its open (docs/cong/go88/HOP-DONG-KENO.md §3.3): bets until <see cref="Closes"/>, when the balls are drawn; the
/// settlement — and the balls on the wire — at <see cref="Settles"/> (round.endat); the table's next round at <see cref="Ends"/>.
/// </summary>
public sealed record TwentyOfEightySchedule
{
    /// <summary>The game's: S+40 close, S+43 settle, S+73 next round.</summary>
    public static TwentyOfEightySchedule Game { get; } = new(TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(43), TimeSpan.FromSeconds(73));

    public TwentyOfEightySchedule(TimeSpan closes, TimeSpan settles, TimeSpan ends)
    {
        if (closes <= TimeSpan.Zero || settles <= closes || ends < settles)
        {
            throw new ArgumentException($"A round closes after it opens, settles after it closes and ends once settled: {closes}, {settles}, {ends}.");
        }

        (Closes, Settles, Ends) = (closes, settles, ends);
    }

    /// <summary>From the open to the close: how long bets are taken.</summary>
    public TimeSpan Closes { get; }

    /// <summary>From the open to the settlement.</summary>
    public TimeSpan Settles { get; }

    /// <summary>From the open to the table's next round.</summary>
    public TimeSpan Ends { get; }
}
