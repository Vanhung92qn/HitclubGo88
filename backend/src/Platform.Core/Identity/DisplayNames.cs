using System.Globalization;
using System.Security.Cryptography;

namespace Platform.Core.Identity;

/// <summary>
/// The display name the server gives a generation-B sign-up (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7). That client sends
/// <c>fullname</c> = <c>username</c> (PopupDangKy), while a display name is shown to every table and chat and must differ from the name
/// that signs in (<see cref="IdentityMessages.DisplayNameSameAsUsername"/>, identity.player's CHECK): the server picks one, and the
/// player is told it in the reply (<c>fullname</c>). Never drawn from the generator of the bots' and the crowds' names (BotNames), whose
/// names read as people's: a person's is plainly given. A name already taken (by anyone: display names are unique) is the caller's to
/// try again, a bounded number of times.
/// </summary>
public interface IDisplayNameSource
{
    /// <summary>A candidate, in <see cref="IdentityRules.IsValidDisplayName"/>'s form.</summary>
    string Draw();
}

/// <summary><c>player</c> and eight random digits: 10^8 names of 14 lowercase letters and digits.</summary>
public sealed class RandomDisplayNames : IDisplayNameSource
{
    public const string Prefix = "player";

    public const int Digits = 8;

    private const int Names = 100_000_000;

    public string Draw() =>
        Prefix + RandomNumberGenerator.GetInt32(0, Names).ToString("D" + Digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}
