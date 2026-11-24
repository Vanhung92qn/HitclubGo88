namespace Platform.Core.Identity;

/// <summary>
/// The numbers of the phone verification the owner chose on 2026-11-24 (docs/THIET-KE-XAC-MINH-SDT.md §12 Q3). Every limit that guards
/// a code is counted in the database, so it holds across restarts.
/// </summary>
public static class PhonePolicy
{
    /// <summary>A code lives 5 minutes: long enough to go to Telegram and back, short enough that an old one is useless.</summary>
    public static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(5);

    /// <summary>"This account wants that number" lives 15 minutes.</summary>
    public static readonly TimeSpan RequestLife = TimeSpan.FromMinutes(15);

    /// <summary>A code dies at its fifth wrong try.</summary>
    public const int WrongTriesPerCode = 5;

    /// <summary>An account that typed this many wrong codes within <see cref="MissWindow"/> may type no more until the oldest leaves it.</summary>
    public const int MissesPerWindow = 10;

    public static readonly TimeSpan MissWindow = TimeSpan.FromHours(1);

    /// <summary>Link codes a number, or a Telegram user, may get within <see cref="CodeWindow"/>.</summary>
    public const int LinkCodesPerWindow = 5;

    /// <summary>Unlink codes an account may have sent to its chat within <see cref="CodeWindow"/>: the bot is not a way to flood a chat.</summary>
    public const int UnlinkCodesPerWindow = 3;

    public static readonly TimeSpan CodeWindow = TimeSpan.FromHours(1);

    /// <summary>A Telegram user gets a new link code at most this often: sharing twice in a row keeps the code just sent.</summary>
    public static readonly TimeSpan LeastBetweenCodes = TimeSpan.FromSeconds(30);
}
