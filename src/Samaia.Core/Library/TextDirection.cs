namespace Samaia.Core.Library;

/// <summary>Direction of a piece of user text (titles, artists), from its first strong letter (Unicode bidi rule P2).</summary>
public static class TextDirection
{
    /// <returns>true = right-to-left, false = left-to-right, null = no letters (inherit the UI direction).</returns>
    public static bool? IsRightToLeft(string? text)
    {
        if (text is null) return null;
        foreach (char c in text)
        {
            if (!char.IsLetter(c)) continue;
            return c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFF';
        }
        return null;
    }
}
