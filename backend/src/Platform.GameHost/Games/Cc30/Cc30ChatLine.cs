using System.Globalization;
using Platform.GameHost.Games.TaiXiu;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.Cc30;

/// <summary>The line a cc30 table's <c>chat-message</c> carries, as the table takes it.</summary>
internal static class Cc30ChatLine
{
    /// <summary>
    /// The text of a <c>chat-message</c>'s <paramref name="content"/>, which the client writes under its own id, "&lt;id&gt;:::&lt;text&gt;": trimmed and
    /// taken as the platform takes a chat line (<see cref="TaiXiuChatCommand.Line"/>), an emotion only one the client has. Null — the line is dropped — for a
    /// line under another id than <paramref name="userId"/>, an empty one, or an emotion the client does not have.
    /// </summary>
    internal static string? Of(string? content, string userId)
    {
        var prefix = userId + Cc30Wire.ChatIdSeparator;
        if (content is null || !content.StartsWith(prefix, StringComparison.Ordinal)
            || TaiXiuChatCommand.Line(content[prefix.Length..].Trim()) is not { Length: > 0 } text)
        {
            return null;
        }

        if (!text.StartsWith(Cc30Wire.EmotionPrefix, StringComparison.Ordinal))
        {
            return text;
        }

        return int.TryParse(text.AsSpan(Cc30Wire.EmotionPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var emotion)
            && emotion is >= 1 and <= Cc30Wire.TotalEmotions
                ? text
                : null;
    }
}
