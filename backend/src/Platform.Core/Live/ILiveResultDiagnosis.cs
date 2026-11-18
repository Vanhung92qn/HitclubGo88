namespace Platform.Core.Live;

/// <summary>
/// Why a game's rules cannot read a Dealer's result (live-core-12) — optional, beside <see cref="ILiveRules"/> on the same class, as
/// <see cref="ILiveJackpotRules"/> is: the core takes it through the rules catalog. When the core freezes a round to refund it because
/// its rules read no result (<c>LiveVoidReason.UnreadableResult</c>), it logs the problem's code and detail; a game without one is
/// logged by its void reason alone. Nothing is stored: the void reason, the result kept verbatim and the conflicts already are (an admin
/// page asks again). Pure: no I/O, no clock — it never throws on a string it cannot read; it names it.
/// </summary>
public interface ILiveResultDiagnosis
{
    /// <summary>The problem with <paramref name="resultRaw"/> as the game's rules see it; null when they see none.</summary>
    LiveResultProblem? Diagnose(string resultRaw);
}

/// <summary>A result's problem: a code that stays (an admin page groups by it), the words for the page in Vietnamese, the detail found.</summary>
/// <param name="Code">Stable, ASCII, e.g. <c>lightning-missing</c>.</param>
/// <param name="Words">What the admin page shows, in Vietnamese.</param>
/// <param name="Detail">What was found: the part of the string that did not read.</param>
public sealed record LiveResultProblem(string Code, string Words, string Detail);
