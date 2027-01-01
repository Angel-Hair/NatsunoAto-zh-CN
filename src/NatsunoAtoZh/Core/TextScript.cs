using System.Text;

namespace NatsunoAtoZh;

internal static class TextScript
{
    /// <summary>
    /// True when the string contains a CJK ideograph (Han character). These
    /// are the characters that may require the bundled Chinese font; digits,
    /// ASCII, punctuation and kana are already covered by the game's fonts.
    /// </summary>
    public static bool ContainsHan(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        foreach (var rune in value.EnumerateRunes())
        {
            if (IsHan(rune.Value))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsHan(int value)
    {
        return (value >= 0x3400 && value <= 0x4DBF) ||
               (value >= 0x4E00 && value <= 0x9FFF) ||
               (value >= 0xF900 && value <= 0xFAFF) ||
               (value >= 0x20000 && value <= 0x2A6DF) ||
               (value >= 0x2A700 && value <= 0x2B73F) ||
               (value >= 0x2B740 && value <= 0x2B81F) ||
               (value >= 0x2B820 && value <= 0x2CEAF) ||
               (value >= 0x2CEB0 && value <= 0x2EBEF) ||
               (value >= 0x2EBF0 && value <= 0x2EE5F) ||
               (value >= 0x2F800 && value <= 0x2FA1F) ||
               (value >= 0x30000 && value <= 0x3134F) ||
               (value >= 0x31350 && value <= 0x323AF);
    }

    public static bool IsJapaneseLetter(char character)
    {
        return (character >= '\u3040' && character <= '\u30ff') ||
               (character >= '\u3400' && character <= '\u4dbf') ||
               (character >= '\u4e00' && character <= '\u9fff') ||
               (character >= '\uf900' && character <= '\ufaff') ||
               (character >= '\uff66' && character <= '\uff9f');
    }
}
