namespace Platform.Identity.Tests;

/// <summary>
/// The Telegram HTML the players' bot may send (PhoneBotWords): <c>&lt;b&gt;</c> and <c>&lt;code&gt;</c> only, closed in order, nothing
/// inside <c>&lt;code&gt;</c>, and <c>&amp;</c>, <c>&lt;</c>, <c>&gt;</c> outside a tag only as <c>&amp;amp;</c> <c>&amp;lt;</c>
/// <c>&amp;gt;</c> <c>&amp;quot;</c> — stricter than Telegram, which answers 400 "can't parse entities" to less. The fake Bot API refuses
/// any sendMessage that breaks it, so every test that makes the bot speak checks its HTML too.
/// </summary>
internal static class TelegramHtml
{
    private static readonly string[] Tags = ["b", "code"];
    private static readonly string[] Entities = ["&amp;", "&lt;", "&gt;", "&quot;"];

    /// <summary>What is wrong with <paramref name="text"/>, or null when Telegram would parse it.</summary>
    public static string? Problem(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var open = new Stack<string>();
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '<':
                    var end = text.IndexOf('>', i);
                    if (end < 0)
                    {
                        return $"an unclosed '<' at {i}";
                    }

                    var tag = text[(i + 1)..end];
                    if (tag.StartsWith('/'))
                    {
                        if (!open.TryPop(out var last) || last != tag[1..])
                        {
                            return $"the closing tag <{tag}> at {i} closes nothing open";
                        }
                    }
                    else if (!Tags.Contains(tag))
                    {
                        return $"the tag <{tag}> at {i}";
                    }
                    else if (open.Contains("code"))
                    {
                        return $"the tag <{tag}> at {i} inside <code>";
                    }
                    else
                    {
                        open.Push(tag);
                    }

                    i = end;
                    break;
                case '>':
                    return $"a stray '>' at {i}";
                case '&':
                    var entity = Entities.FirstOrDefault(e => string.CompareOrdinal(text, i, e, 0, e.Length) == 0);
                    if (entity is null)
                    {
                        return $"a stray '&' at {i}";
                    }

                    i += entity.Length - 1;
                    break;
            }
        }

        return open.Count == 0 ? null : $"<{open.Peek()}> never closed";
    }
}
