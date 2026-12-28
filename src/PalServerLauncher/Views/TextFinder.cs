namespace PalServerLauncher.Views;

/// <summary>Plain-text find logic for the mod config editor's find bar, with wrap-around navigation.</summary>
internal static class TextFinder
{
    /// <summary>
    /// Finds the next (or previous) occurrence of <paramref name="query"/> starting from <paramref name="caret"/>,
    /// wrapping around the document. Returns -1 when there is no match.
    /// </summary>
    /// <param name="caret">For forward searches, the index to start at; for backward searches, matches must start before it.</param>
    public static int Find(string text, string query, int caret, bool forward, bool matchCase)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query))
            return -1;
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        caret = Math.Clamp(caret, 0, text.Length);

        if (forward)
        {
            var index = text.IndexOf(query, caret, comparison);
            return index >= 0 ? index : text.IndexOf(query, 0, comparison);
        }

        // LastIndexOf only returns matches that lie entirely at or before its start index.
        var before = caret > 0 ? text.LastIndexOf(query, caret - 1, comparison) : -1;
        return before >= 0 ? before : text.LastIndexOf(query, comparison);
    }

    /// <summary>Counts non-overlapping matches and returns the 1-based position of the match at <paramref name="matchStart"/> (0 if none).</summary>
    public static (int Position, int Total) Count(string text, string query, int matchStart, bool matchCase)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query))
            return (0, 0);
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int total = 0, position = 0;
        for (var i = text.IndexOf(query, 0, comparison); i >= 0; i = text.IndexOf(query, i + query.Length, comparison))
        {
            total++;
            if (i == matchStart)
                position = total;
        }
        return (position, total);
    }
}
