using System.Collections.Immutable;
using System.Text.Json.Nodes;

namespace Platform.GameHost.CardBots;

/// <summary>How a bot plays: the admin's "Sức chơi" (docs/THIET-KE-BOT-GAME-BAI.md §5.0; <c>game.card_bot_settings.skill</c>).</summary>
internal enum CardBotSkill
{
    /// <summary>"Mới tập": a random legal move.</summary>
    Novice = 1,

    /// <summary>"Mốc": hand-written play.</summary>
    Baseline = 2,

    /// <summary>"Cao thủ": the game's best brain (the baseline until the game has one).</summary>
    Expert = 3,
}

/// <summary>How long a person takes over what a bot is about to send.</summary>
internal enum CardBotPace
{
    /// <summary>A word at the table — "ready", "start": half a second to two.</summary>
    Word = 1,

    /// <summary>A move: the admin's think time, never past the game's <see cref="ICardBotGame.MostThink"/>.</summary>
    Move = 2,

    /// <summary>Mậu Binh's arranging of thirteen cards: the admin's arrange time, never past the game's <see cref="ICardBotGame.MostThink"/>.</summary>
    Arrange = 3,
}

/// <summary>
/// What a bot wants to send now: a room command exactly as a client sends it — <paramref name="Body"/> is <c>{cmd, …}</c> —
/// and how long a person would take over it. <paramref name="Key"/> says what it is (a move's cards, "ready"): while the bot
/// still wants the same thing, the time it has thought so far counts.
/// </summary>
internal sealed record CardBotIntent(string Key, long Command, JsonObject Body, CardBotPace Pace);

/// <summary>
/// The bots of ONE card game: what a bot of it does at a table. A bot's seat (<see cref="CardBotSeat"/>) drives it and
/// hands it the frames the seat is told — the bytes a client reads — and nothing wider (CLAUDE.md rule 17).
/// </summary>
internal interface ICardBotGame
{
    /// <summary>The client's <c>gid</c>.</summary>
    int GameId { get; }

    /// <summary>The longest a bot thinks over a move — or arranges — whatever the admin set: well inside the game's clock.</summary>
    TimeSpan MostThink { get; }

    /// <param name="buyIn">At a game of the table stack: the chips the bot buys when it sits down, and again when it runs short; 0 at a game that holds per round.</param>
    ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn);
}

/// <summary>
/// ONE bot at ONE table: every frame its seat is told goes in, what it wants to send comes out. Called by its seat's loop
/// alone, one call at a time; it has no clock of its own — the seat brings the time.
/// </summary>
internal interface ICardBotPlayer
{
    /// <summary>The seat is dealt into a round being played: it may not leave before the round's end.</summary>
    bool InRound { get; }

    /// <summary>
    /// The round the seat is dealt into is near its end, by what the seat's own frames told it: where a bot of a round staged
    /// for a person holds it (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E). False out of a round.
    /// </summary>
    bool NearTheEnd { get; }

    /// <summary>Rounds the bot was dealt into that have ended since it sat down.</summary>
    int RoundsPlayed { get; }

    /// <summary>A frame the seat was told, as the client reads it: <c>[type, payload]</c>.</summary>
    void Read(JsonArray frame);

    /// <summary>
    /// THE WHOLE TRUTH of the round the seat is in (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F: the super-expert that sees
    /// every hand): every dealt seat's own frame, <paramref name="truth"/>[i].Seat the seat that frame[i] belongs to and
    /// frame[i] the view that seat alone would read — its cards in it. The seat's own is among them. Handed in process at
    /// the deal and on a resume, before the decision; a player that does not look at other hands ignores it (the default).
    /// </summary>
    void See(ImmutableArray<(int Seat, JsonArray Frame)> truth)
    {
    }

    /// <summary>What the bot wants to send now; null for nothing.</summary>
    CardBotIntent? Want(DateTimeOffset now);

    /// <summary>The seat sent <paramref name="intent"/>: the bot does not want it again before the table answers.</summary>
    void Sent(CardBotIntent intent, DateTimeOffset now);

    /// <summary>The words of the table's refusal (cmd 1) of something the bot sent, once; null when there is none.</summary>
    string? TakeRefusal();
}
