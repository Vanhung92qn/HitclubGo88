namespace Platform.Infrastructure.Games.Live.C5;

/// <summary>
/// Tells which upstream round a C5 frame is about (docs/THIET-KE-LIVE.md §4.3), for one connection. The upstream names a round
/// two ways: its number (<c>roundNumber</c>, our session id) and its wire id (<c>roundId</c>, e.g. <c>77784-&lt;ms&gt;</c>); a
/// win result (code 104) carries only the wire id. Money is settled against what the feed records, so a result must land on
/// ITS round: the id is learned from every frame that names both, and a result is placed by its id — never on "the round that
/// was betting last", which a late 104 would put on the NEXT round. A result with no id at all goes only to the newest round,
/// and only once that round has left betting (a result never belongs to a round still taking bets); anything else is not placed
/// (the next connection's initial frame backfills it by number).
/// </summary>
public sealed class C5RoundTracker
{
    /// <summary>The wire ids remembered (the newest ones); a result arrives well within a few rounds of its round.</summary>
    public const int MostKeys = 64;

    private readonly Dictionary<string, long> _numberByKey = new(StringComparer.Ordinal);
    private readonly Queue<string> _keys = new();
    private long _opened;

    /// <summary>The newest round number any round update named (0 before the first).</summary>
    public long CurrentRound { get; private set; }

    /// <summary>The state the newest round update gave for <see cref="CurrentRound"/> (betting, locked, waiting, showResults…).</summary>
    public string? CurrentState { get; private set; }

    /// <summary>Learns a round's wire id from a frame that names both it and the round's number (ignored otherwise).</summary>
    public void Learn(string? roundKey, long? roundNumber)
    {
        if (string.IsNullOrEmpty(roundKey) || roundNumber is not > 0)
        {
            return;
        }

        if (!_numberByKey.ContainsKey(roundKey))
        {
            _keys.Enqueue(roundKey);
            while (_keys.Count > MostKeys)
            {
                _numberByKey.Remove(_keys.Dequeue());
            }
        }

        _numberByKey[roundKey] = roundNumber.Value;
    }

    /// <summary>
    /// A round update (code 101): learns the round's id and keeps the newest round's state. True the first time this connection
    /// sees a round betting — the moment to record it open.
    /// </summary>
    public bool OnRoundUpdate(long? roundNumber, string? roundKey, string? state)
    {
        if (roundNumber is not > 0)
        {
            return false;
        }

        Learn(roundKey, roundNumber);
        if (roundNumber.Value >= CurrentRound)
        {
            CurrentRound = roundNumber.Value;
            CurrentState = state;
        }

        if (!IsBetting(state) || roundNumber.Value == _opened)
        {
            return false;
        }

        _opened = roundNumber.Value;
        return true;
    }

    /// <summary>The round number a win result (code 104) settles, or null when it cannot be told for sure.</summary>
    public long? RoundOfResult(long? roundNumber, string? roundKey)
    {
        if (roundNumber is > 0)
        {
            return roundNumber;
        }

        if (!string.IsNullOrEmpty(roundKey))
        {
            return _numberByKey.TryGetValue(roundKey, out var number) ? number : null;
        }

        return CurrentRound > 0 && CurrentState is not null && !IsBetting(CurrentState) ? CurrentRound : null;
    }

    /// <summary>Whether a round state takes bets.</summary>
    public static bool IsBetting(string? state) => string.Equals(state, "betting", StringComparison.OrdinalIgnoreCase);
}
