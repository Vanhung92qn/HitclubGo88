using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Platform.Core.Live;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// A fake Dealer (docs/THIET-KE-LIVE.md §6.5): it writes a round of a live game into the mirror exactly as the feeds do — phase 1, then
/// phase 2 — through <see cref="ILiveRoundStore"/>, for the host tests, a client run on a laptop and the operator's
/// <c>live-fake-round</c>. Its rounds take session ids from a range no upstream uses (from 9·10^15, still under 2^53 for the client),
/// so a fake round never meets a real one; and it is written only where nothing real is (<see cref="Refusal"/>).
/// </summary>
public sealed class LiveFakeFeed(ILiveRoundStore store, TimeProvider time)
{
    /// <summary>The first session id of the fake range: no upstream numbers its rounds this high, and the range stays JavaScript-safe.</summary>
    public const long FirstSessionId = 9_000_000_000_000_000;

    /// <summary>The configuration key that allows fake rounds at all; no compose file ever sets it.</summary>
    public const string AllowedKey = "Live:Fake:Allowed";

    /// <summary>The longest a fake round takes bets, or waits for its result after its close.</summary>
    public static readonly TimeSpan MostTime = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The live games: the nine, Đợt Live 2's four (313, 325, 328, 435; live-core-10, V450) and the gen-B portals' two (Live Tài Xỉu 2305,
    /// Live Xóc Đĩa 2306; docs/cong/THIET-KE-LIVE-DOI-B.md, V587). A lane never edits this set but with the database's lists, in one step.
    /// </summary>
    public static readonly IReadOnlySet<int> Games = new HashSet<int> { 305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435, 2305, 2306 };

    /// <summary>Whether a session id is a fake round's.</summary>
    public static bool IsFake(long sessionId) => sessionId >= FirstSessionId;

    /// <summary>
    /// Why no fake round may be written with <paramref name="configuration"/>, or null when one may: only with <see cref="AllowedKey"/>
    /// set, with the feeds off (<c>Live:Enabled</c>) and no relay (<c>Live:Mode</c> Relay) — beside real rounds a fake one would be taken
    /// for the newest Dealer round.
    /// </summary>
    public static string? Refusal(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!configuration.GetValue<bool>(AllowedKey))
        {
            return $"fake rounds are not allowed here ({AllowedKey} is not set)";
        }

        if (configuration.GetValue<LiveMode?>($"{LiveOptions.SectionName}:{nameof(LiveOptions.Mode)}") == LiveMode.Relay)
        {
            // A receiving server's rounds are its relay's source's (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11, the lead's Q-R8).
            return "this server takes its rounds from a relay (Live:Mode is Relay): a fake round would sit beside the source's";
        }

        return configuration.GetValue<bool>($"{LiveOptions.SectionName}:{nameof(LiveOptions.Enabled)}")
            ? "the live feeds run here (Live:Enabled): a fake round would sit beside the real ones"
            : null;
    }

    /// <summary>A session id for a fake round opened now: the range's start plus the clock's milliseconds.</summary>
    public long NextSessionId() => FirstSessionId + time.GetUtcNow().ToUnixTimeMilliseconds();

    /// <summary>Opens fake round <paramref name="sessionId"/> of <paramref name="gameId"/>: it takes bets from now for <paramref name="bet"/>.</summary>
    public Task OpenAsync(int gameId, long sessionId, TimeSpan bet, CancellationToken cancellationToken) =>
        OpenAsync(gameId, sessionId, bet, jackpot: null, cancellationToken);

    /// <summary>
    /// <see cref="OpenAsync(int, long, TimeSpan, CancellationToken)"/> with the jackpot the round opens with, as 1955 says it (§5.14): a
    /// round to try a Sunwin pop on.
    /// </summary>
    public async Task OpenAsync(int gameId, long sessionId, TimeSpan bet, LiveFakeJackpot? jackpot, CancellationToken cancellationToken)
    {
        await OpenRoundAsync(gameId, sessionId, bet, cancellationToken).ConfigureAwait(false);
        if (jackpot is not null)
        {
            await store.RecordJackpotAsync(gameId, sessionId, new LiveJackpotSighting(Amount: jackpot.Amount), cancellationToken).ConfigureAwait(false);
        }
    }

    private Task OpenRoundAsync(int gameId, long sessionId, TimeSpan bet, CancellationToken cancellationToken)
    {
        Check(gameId, sessionId);
        if (bet < TimeSpan.FromSeconds(1) || bet > MostTime)
        {
            throw new ArgumentOutOfRangeException(nameof(bet), bet, $"A fake round takes bets for 1 s to {MostTime}.");
        }

        var now = time.GetUtcNow();
        return store.OpenWithKeyAsync(gameId, sessionId, roundKey: null, now, now + bet, (int)Math.Ceiling(bet.TotalSeconds), isJackpot: false, "Fake", cancellationToken);
    }

    /// <summary>Gives fake round <paramref name="sessionId"/> its Dealer result, as a feed does: the first result written wins.</summary>
    public Task<LiveSettleOutcome> RevealAsync(int gameId, long sessionId, string resultRaw, CancellationToken cancellationToken) =>
        RevealAsync(gameId, sessionId, resultRaw, jackpot: null, cancellationToken);

    /// <summary>
    /// <see cref="RevealAsync(int, long, string, CancellationToken)"/> with the jackpot's result as Sunwin's 1962 and 1956 say it (§5.14):
    /// its result string, the amount the result came with and the round's contribution — written before the round's result, as the feed does.
    /// </summary>
    public async Task<LiveSettleOutcome> RevealAsync(
        int gameId, long sessionId, string resultRaw, LiveFakeJackpot? jackpot, CancellationToken cancellationToken)
    {
        Check(gameId, sessionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(resultRaw);
        if (jackpot is not null)
        {
            await store.RecordJackpotAsync(
                    gameId, sessionId,
                    new LiveJackpotSighting(AmountAtResult: jackpot.AmountAtResult ?? jackpot.Amount, Accumulation: jackpot.Accumulation, Raw: jackpot.Raw),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var json = JsonSerializer.Serialize(new Dictionary<string, object> { ["result"] = resultRaw, ["fake"] = true });
        return await store.SettleAsync(
                gameId, sessionId, resultRaw, json, betTypeResult: null, jackpotRaw: jackpot?.Raw, isJackpot: jackpot?.Popped ?? false, time.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The Dealer of a lightning table locks fake round <paramref name="sessionId"/> and shows <paramref name="lightning"/> (its one form,
    /// <see cref="LiveLightning"/>; null: none yet; live-core-11), as a C5 feed records it from a 'locked' frame: no round of ours opens
    /// on it and no bet is taken from then on. False when the round is not open.
    /// </summary>
    public Task<bool> LockAsync(int gameId, long sessionId, string? lightning, CancellationToken cancellationToken)
    {
        Check(gameId, sessionId);
        return store.RecordLockAsync(gameId, sessionId, lightning, cancellationToken);
    }

    /// <summary>
    /// Gives fake round <paramref name="sessionId"/> of a lightning table its Dealer result with the multipliers of the same frame, as a C5
    /// feed records a 101 'result' frame: '&lt;result&gt;|&lt;lightning&gt;', the first result written wins.
    /// </summary>
    public Task<LiveSettleOutcome> RevealWithLightningAsync(int gameId, long sessionId, string resultRaw, string lightning, CancellationToken cancellationToken) =>
        RevealWithLightningAsync(gameId, sessionId, resultRaw, lightning, jackpot: null, cancellationToken);

    /// <summary>
    /// <see cref="RevealWithLightningAsync(int, long, string, string, CancellationToken)"/> with the round's jackpot, as a C5 feed records the
    /// 104 of a table whose slot names its lightning (live-core-15, Xóc Đĩa JP 329): the pool at the result kept first, then the result with
    /// the slot's lightning, the slot and the pop flag.
    /// </summary>
    public async Task<LiveSettleOutcome> RevealWithLightningAsync(
        int gameId, long sessionId, string resultRaw, string lightning, LiveFakeJackpot? jackpot, CancellationToken cancellationToken)
    {
        Check(gameId, sessionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(resultRaw);
        if (jackpot is not null)
        {
            await store.RecordJackpotAsync(
                    gameId, sessionId,
                    new LiveJackpotSighting(AmountAtResult: jackpot.AmountAtResult ?? jackpot.Amount, Accumulation: jackpot.Accumulation, Raw: jackpot.Raw),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var json = JsonSerializer.Serialize(new Dictionary<string, object?> { ["result"] = resultRaw, ["lightning"] = lightning, ["fake"] = true });
        return await store.SettleWithLightningAsync(
                gameId, sessionId, resultRaw, lightning, json, jackpotRaw: jackpot?.Raw, isJackpot: jackpot?.Popped ?? false, time.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// One whole fake round of a lightning table: opened now; at the end of its betting the Dealer locks it and shows
    /// <paramref name="lightning"/>; <paramref name="revealAfter"/> later its result, with that lightning.
    /// </summary>
    public async Task<LiveFakeRound> PlayAsync(
        int gameId, string resultRaw, TimeSpan bet, TimeSpan revealAfter, string lightning, CancellationToken cancellationToken)
    {
        if (revealAfter < TimeSpan.Zero || revealAfter > MostTime)
        {
            throw new ArgumentOutOfRangeException(nameof(revealAfter), revealAfter, $"A fake round is revealed 0 s to {MostTime} after its close.");
        }

        var sessionId = NextSessionId();
        await OpenAsync(gameId, sessionId, bet, cancellationToken).ConfigureAwait(false);
        var openedAt = time.GetUtcNow();
        await Task.Delay(bet, time, cancellationToken).ConfigureAwait(false);
        await LockAsync(gameId, sessionId, lightning, cancellationToken).ConfigureAwait(false);
        await Task.Delay(revealAfter, time, cancellationToken).ConfigureAwait(false);
        var outcome = await RevealWithLightningAsync(gameId, sessionId, resultRaw, lightning, cancellationToken).ConfigureAwait(false);
        return new LiveFakeRound(gameId, sessionId, openedAt, time.GetUtcNow(), outcome);
    }

    /// <summary>One whole fake round: opened now, its betting time, <paramref name="revealAfter"/> more, then its result.</summary>
    public Task<LiveFakeRound> PlayAsync(int gameId, string resultRaw, TimeSpan bet, TimeSpan revealAfter, CancellationToken cancellationToken) =>
        PlayAsync(gameId, resultRaw, bet, revealAfter, jackpot: null, cancellationToken);

    /// <summary><see cref="PlayAsync(int, string, TimeSpan, TimeSpan, CancellationToken)"/> with a jackpot (§5.14).</summary>
    public async Task<LiveFakeRound> PlayAsync(
        int gameId, string resultRaw, TimeSpan bet, TimeSpan revealAfter, LiveFakeJackpot? jackpot, CancellationToken cancellationToken)
    {
        if (revealAfter < TimeSpan.Zero || revealAfter > MostTime)
        {
            throw new ArgumentOutOfRangeException(nameof(revealAfter), revealAfter, $"A fake round is revealed 0 s to {MostTime} after its close.");
        }

        var sessionId = NextSessionId();
        await OpenAsync(gameId, sessionId, bet, jackpot, cancellationToken).ConfigureAwait(false);
        var openedAt = time.GetUtcNow();
        await Task.Delay(bet + revealAfter, time, cancellationToken).ConfigureAwait(false);
        var outcome = await RevealAsync(gameId, sessionId, resultRaw, jackpot, cancellationToken).ConfigureAwait(false);
        return new LiveFakeRound(gameId, sessionId, openedAt, time.GetUtcNow(), outcome);
    }

    private static void Check(int gameId, long sessionId)
    {
        if (!Games.Contains(gameId))
        {
            throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not a live game.");
        }

        if (!IsFake(sessionId) || sessionId > Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(sessionId), sessionId, "A fake round's session id is in the fake range.");
        }
    }
}

/// <summary>
/// A fake round's jackpot (§5.14): the amount it opens with (1955), its result string (1962, 1956: "3,3" for Tài Xỉu, "5,5,5,5" for Xóc Đĩa),
/// the amount its result comes with (1956; null: the same), its contribution, and Sunwin's own word on whether the round popped (1956's
/// isJackpot, live-core-8: a pop needs it, the rules then say on which gates). Yes by default: the fake Dealer pops where the game's rules
/// read a pop; <c>Popped: false</c> plays 13/11's rounds — the rules' pop that Sunwin did not pop.
/// </summary>
public sealed record LiveFakeJackpot(long Amount, string Raw, long? AmountAtResult = null, long Accumulation = 0, bool Popped = true);

/// <summary>A fake round written: its game, its session id, when it opened and was revealed, and what the mirror said to its result.</summary>
public sealed record LiveFakeRound(int GameId, long SessionId, DateTimeOffset OpenedAt, DateTimeOffset RevealedAt, LiveSettleOutcome Outcome);
