namespace Platform.GameHost.Games.Bots;

/// <summary>
/// Lines put together from pieces, so a stock of a few forms says a great many things: in a form, <c>(a|b|)</c> is one of its pieces, or
/// nothing. Pure: the random source is given.
/// </summary>
internal static class ChatForms
{
    /// <summary>One of <paramref name="pool"/>.</summary>
    public static string Pick(string[] pool, Random random)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(random);
        return pool[random.Next(pool.Length)];
    }

    /// <summary>One of the forms of <paramref name="pool"/>, with one piece of every <c>(a|b|)</c>, the innermost first.</summary>
    public static string Line(string[] pool, Random random)
    {
        var form = Pick(pool, random);
        while (form.IndexOf(')', StringComparison.Ordinal) is >= 0 and var close)
        {
            var open = form.LastIndexOf('(', close);
            form = string.Concat(form.AsSpan(0, open), Pick(form[(open + 1)..close].Split('|'), random), form.AsSpan(close + 1));
        }

        return form;
    }
}
