using System.Globalization;
using System.Text;

namespace soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;

/// <summary>
/// Folds text for search so that the way a word is typed does not hide it: lower case; alef with hamza or madda to
/// plain alef; alef maqsura to ya; ta marbuta to ha; Arabic-Indic and extended digits to 0-9; diacritics (tashkeel),
/// tatweel and bidi control marks removed. The original text is never changed.
/// </summary>
public static class ArabicText
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (var raw in text.Normalize(NormalizationForm.FormC))
        {
            var c = raw switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ى' => 'ي',
                'ة' => 'ه',
                >= '٠' and <= '٩' => (char)('0' + (raw - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (raw - '۰')),
                _ => raw,
            };
            if (c is 'ـ' or '\u200E' or '\u200F' or '\u202A' or '\u202B' or '\u202C' or '\u2066' or '\u2067' or '\u2068' or '\u2069') continue;
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark && c is >= '\u064B' and <= '\u065F') continue;
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString().Trim();
    }
}
