using System.Text.RegularExpressions;

namespace NatsunoAtoZh;

internal static class TextFilters
{
    private static readonly Regex AnyCjk = new Regex(
        @"[\u3040-\u30ff\u3400-\u4dbf\u4e00-\u9fff]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex TechnicalStats = new Regex(
        @"^\s*\d+(?:\.\d+)?\s*%\s*\|\s*痛みしきい値:",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool LooksJapanese(string value)
    {
        return !string.IsNullOrEmpty(value) && AnyCjk.IsMatch(value);
    }

    public static bool IsIgnoredText(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        if (TechnicalStats.IsMatch(value))
        {
            return true;
        }

        if (value.Contains("痛みしきい値:", System.StringComparison.Ordinal) &&
            value.Contains("快感計算量:", System.StringComparison.Ordinal) &&
            value.Contains("LVL:", System.StringComparison.Ordinal))
        {
            return true;
        }

        return value.Contains("<noparse>ver", System.StringComparison.Ordinal) &&
               value.Contains("</noparse>", System.StringComparison.Ordinal);
    }
}
