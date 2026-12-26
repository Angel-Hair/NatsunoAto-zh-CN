using System;
using System.Text;
using TMPro;

namespace NatsunoAtoZh;

internal static class FontCoverage
{
    /// <summary>
    /// Ask the TMP asset itself whether it can provide every required character.
    /// For dynamic assets TMP adds missing glyphs on demand while checking, so
    /// this is only used for non-bundled font candidates. Returns false when
    /// the TMP API itself is unavailable.
    /// </summary>
    public static bool TryFindMissing(
        TMP_FontAsset asset, string requiredChars, out string missing)
    {
        missing = string.Empty;
        if (asset == null || string.IsNullOrEmpty(requiredChars))
        {
            return true;
        }

        try
        {
            if (asset.HasCharacters(
                    requiredChars, out var missingCharacters, false, true))
            {
                return true;
            }

            if (missingCharacters == null || missingCharacters.Length == 0)
            {
                return false;
            }

            var builder = new StringBuilder(missingCharacters.Length);
            foreach (var unicode in missingCharacters)
            {
                if (unicode <= 0xFFFF)
                {
                    builder.Append((char)unicode);
                }
                else
                {
                    var value = unicode - 0x10000;
                    builder.Append((char)(0xD800 + (value >> 10)));
                    builder.Append((char)(0xDC00 + (value & 0x3FF)));
                }
            }

            missing = builder.ToString();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
