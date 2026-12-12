using System.Globalization;
using System.Text;

namespace Samaia.Core.Library;

/// <summary>
/// Folds text for search so users find what they mean, not what they typed exactly: case, Latin accents,
/// Arabic tashkeel/tatweel, and common Arabic letter variants (hamza seats, alef forms, ى/ي, ة/ه).
/// The same function runs on indexed text and on queries.
/// </summary>
public static class SearchText
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (char c0 in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c0) == UnicodeCategory.NonSpacingMark) continue; // harakat, shadda, accents
            char c = c0 switch
            {
                '\u0640' => '\0',                                   // tatweel
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ى' or 'ئ' => 'ي',
                'ؤ' => 'و',
                'ة' => 'ه',
                _ => char.ToLowerInvariant(c0),
            };
            if (c != '\0') sb.Append(c);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Builds an FTS5 MATCH expression: every word must match as a prefix. Returns null for an empty query.</summary>
    public static string? ToFtsQuery(string? query)
    {
        var words = Normalize(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray()))
            .Where(w => w.Length > 0)
            .Take(12)
            .ToList();
        return words.Count == 0 ? null : string.Join(' ', words.Select(w => $"\"{w}\"*"));
    }
}
