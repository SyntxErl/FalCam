using System.Globalization;
using System.Text;

namespace Falcam.Core.Text;

/// <summary>Search that forgives how a name is typed, in the same way on every Windows language.</summary>
public static class SearchText
{
    /// <summary>Whether every typed word appears. Capitals, accents, spaces, dashes and slashes do not matter.</summary>
    public static bool Matches(string text, string typed)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(typed);
        string plain = Plain(text);
        return typed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .All(word => plain.Contains(Plain(word), StringComparison.Ordinal));
    }

    /// <summary>Letters and digits only, without accents and in one case. The four forms of i become one.</summary>
    private static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormKD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is ' ' or '-' or '/' or '_') continue;
            plain.Append(c == 'ı' ? 'i' : char.ToLowerInvariant(c));
        }
        return plain.ToString();
    }
}
