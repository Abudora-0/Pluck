namespace Pluck.Core.Search;

public static class FuzzyMatcher
{
    private const int SubstringBase = 100;
    private const int BoundaryBonus = 30;
    private const int PrefixBonus = 20;

    /// <summary>Best score a single token can reach, used to normalise quality.</summary>
    public const int MaxTokenScore = SubstringBase + BoundaryBonus + PrefixBonus;

    public static ulong CharMask(ReadOnlySpan<char> text)
    {
        ulong mask = 0;
        foreach (var c in text) mask |= 1UL << (char.ToLowerInvariant(c) & 63);
        return mask;
    }

    /// <summary>
    /// Scores <paramref name="token"/> against <paramref name="text"/>, case-insensitively.
    /// Returns 0 for no match. When <paramref name="positions"/> is given, matched indexes are added to it.
    /// </summary>
    public static int Score(ReadOnlySpan<char> text, ReadOnlySpan<char> token, List<int>? positions = null)
    {
        if (token.IsEmpty || token.Length > text.Length) return 0;
        var score = ScoreSubstring(text, token, positions);
        return score > 0 ? score : ScoreSubsequence(text, token, positions);
    }

    private static int ScoreSubstring(ReadOnlySpan<char> text, ReadOnlySpan<char> token, List<int>? positions)
    {
        int best = 0, bestAt = -1, from = 0;
        while (from <= text.Length - token.Length)
        {
            var found = text[from..].IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (found < 0) break;
            var at = from + found;
            var score = SubstringBase
                + (IsBoundary(text, at) ? BoundaryBonus : 0)
                + (at == 0 ? PrefixBonus : 0)
                - Math.Min(at, 20) / 2
                - Math.Min(text.Length - token.Length, 40) / 4;
            if (score > best) (best, bestAt) = (score, at);
            from = at + 1;
        }
        if (bestAt >= 0 && positions is not null)
        {
            for (var i = 0; i < token.Length; i++) positions.Add(bestAt + i);
        }
        return best;
    }

    private static int ScoreSubsequence(ReadOnlySpan<char> text, ReadOnlySpan<char> token, List<int>? positions)
    {
        Span<int> tight = token.Length <= 64 ? stackalloc int[token.Length] : new int[token.Length];
        if (!AlignTight(text, token, tight)) return 0;
        var tightScore = Evaluate(text, tight);
        Span<int> initials = token.Length <= 64 ? stackalloc int[token.Length] : new int[token.Length];
        // An unbroken run cannot be improved on, so the second alignment is only tried when there are gaps.
        var initialsScore = 0;
        if (tight[^1] - tight[0] >= token.Length)
        {
            AlignToWords(text, token, initials);
            initialsScore = Evaluate(text, initials);
        }
        var score = Math.Max(tightScore, initialsScore);
        if (score > 0 && positions is not null)
        {
            foreach (var i in initialsScore > tightScore ? initials : tight) positions.Add(i);
        }
        return score;
    }

    /// <summary>A forward pass finds where a match can end, a backward pass pulls the start close to it.</summary>
    private static bool AlignTight(ReadOnlySpan<char> text, ReadOnlySpan<char> token, Span<int> found)
    {
        var t = 0;
        var end = -1;
        for (var i = 0; i < text.Length; i++)
        {
            if (!Same(text[i], token[t])) continue;
            if (++t == token.Length) { end = i; break; }
        }
        if (end < 0) return false;

        t = token.Length - 1;
        for (var i = end; t >= 0; i--)
        {
            if (Same(text[i], token[t])) found[t--] = i;
        }
        return true;
    }

    /// <summary>Prefers carrying on a run, then jumping to the start of a word, so "rf" finds "Report_final".</summary>
    private static void AlignToWords(ReadOnlySpan<char> text, ReadOnlySpan<char> token, Span<int> found)
    {
        // The latest position each character can take while the rest of the token still fits.
        Span<int> latest = token.Length <= 64 ? stackalloc int[token.Length] : new int[token.Length];
        var t = token.Length - 1;
        for (var i = text.Length - 1; t >= 0; i--)
        {
            if (Same(text[i], token[t])) latest[t--] = i;
        }

        var from = 0;
        for (t = 0; t < token.Length; t++)
        {
            var chosen = -1;
            for (var i = from; i <= latest[t]; i++)
            {
                if (!Same(text[i], token[t])) continue;
                if (chosen < 0) chosen = i;
                if ((t > 0 && i == from) || IsBoundary(text, i)) { chosen = i; break; }
            }
            found[t] = chosen;
            from = chosen + 1;
        }
    }

    private static int Evaluate(ReadOnlySpan<char> text, ReadOnlySpan<int> found)
    {
        var score = 20;
        var boundaries = 0;
        for (var t = 0; t < found.Length; t++)
        {
            if (t > 0 && found[t] == found[t - 1] + 1) score += 8;
            if (IsBoundary(text, found[t])) { score += 10; boundaries++; }
        }
        var gaps = found[^1] - found[0] + 1 - found.Length;
        score -= Math.Min(gaps, 40);

        // Letters spread across a long span are noise unless most of them start words.
        var scattered = gaps > found.Length * 2 && boundaries * 2 <= found.Length;
        return scattered ? 0 : Math.Clamp(score, 0, SubstringBase - 20);
    }

    // Runs millions of times per keystroke, so plain ASCII skips the culture tables.
    private static bool Same(char a, char b)
    {
        if (a == b) return true;
        if ((a | b) < 128) return (a | 0x20) == (b | 0x20) && (uint)((a | 0x20) - 'a') <= 'z' - 'a';
        return char.ToLowerInvariant(a) == char.ToLowerInvariant(b);
    }

    private static bool IsBoundary(ReadOnlySpan<char> text, int i)
    {
        if (i == 0) return true;
        var before = text[i - 1];
        if (!char.IsLetterOrDigit(before)) return true;
        if (char.IsLower(before) && char.IsUpper(text[i])) return true;
        return char.IsDigit(text[i]) != char.IsDigit(before);
    }
}
