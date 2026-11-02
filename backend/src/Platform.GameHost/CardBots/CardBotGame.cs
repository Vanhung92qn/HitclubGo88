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

/// <summary>How much a move asks of a person: what a bot's time over it goes by (<see cref="CardBotThinking"/>).</summary>
internal enum CardBotEffort
{
    /// <summary>Nothing to weigh: no play beats the table, the one thing to do.</summary>
    Nothing = 0,

    /// <summary>A plain choice: the last cards, a free check, a draw.</summary>
    Easy = 1,

    /// <summary>A move like most.</summary>
    Usual = 2,

    /// <summary>A real decision: the opening of a long hand, a two or a bomb, a catch let go, a big bet.</summary>
    Hard = 3,
}

/// <summary>
/// What a bot wants to send now: a room command exactly as a client sends it — <paramref name="Body"/> is <c>{cmd, …}</c> —
/// and how long a person would take over it. <paramref name="Key"/> says what it is (a move's cards, "ready"): while the bot
/// still wants the same thing, the time it has thought so far counts.
/// </summary>
/// <param name="Effort">How much the move asks of a person.</param>
/// <param name="Cards">How many cards a person picks out for it: a long play takes its fingers longer.</param>
/// <param name="Latest">The latest it goes, however long the bot would think: for what has a clock of its own, shorter than a turn.</param>
internal sealed record CardBotIntent(string Key, long Command, JsonObject Body, CardBotPace Pace, CardBotEffort Effort = CardBotEffort.Usual, int Cards = 1, DateTimeOffset? Latest = null);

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

    /// <summary>How long a page shows the deal: no bot moves before it has run out (the plainest tell of a machine: the owner, 2026-11-01).</summary>
    TimeSpan DealAnimation { get; }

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
    /// The table gave the seat's turn a new clock: a hold of the round ended (docs/THIET-KE-BOT-GAME-BAI.md §4.8, part E). What the player
    /// planned by the clock it had starts over. A player whose turn is one move has nothing to start over (the default).
    /// </summary>
    void ClockRenewed()
    {
    }

    /// <summary>
    /// THE WHOLE TRUTH of the round the seat is in (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F: the super-expert that sees every
    /// hand), the last the table showed: shown before the frames of the step it follows, so it is there when a frame says it
    /// is the seat's turn. A player that does not look at other hands ignores it (the default).
    /// </summary>
    void See(CardBotSight sight)
    {
    }

    /// <summary>What the bot wants to send now; null for nothing.</summary>
    CardBotIntent? Want(DateTimeOffset now);

    /// <summary>The seat sent <paramref name="intent"/>: the bot does not want it again before the table answers.</summary>
    void Sent(CardBotIntent intent, DateTimeOffset now);

    /// <summary>The words of the table's refusal (cmd 1) of something the bot sent, once; null when there is none.</summary>
    string? TakeRefusal();
}
