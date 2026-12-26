using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

namespace NatsunoAtoZh;

internal static class GlyphVerifier
{
    public static string FindMissing(TMP_Text text)
    {
        if (text == null || text.font == null)
        {
            return string.Empty;
        }

        string source = null;
        try
        {
            source = text.GetParsedText();
        }
        catch
        {
            // Fall back to the raw rich-text string below.
        }

        if (string.IsNullOrEmpty(source))
        {
            try
            {
                source = text.text;
            }
            catch
            {
                return string.Empty;
            }
        }

        return FindMissing(text.font, source);
    }

    public static string FindMissing(TMP_FontAsset font, string source)
    {
        if (font == null || string.IsNullOrEmpty(source))
        {
            return string.Empty;
        }

        return MissingCharacters(source, character =>
        {
            try
            {
                return font.HasCharacter(character, true, true);
            }
            catch
            {
                return true;
            }
        });
    }

    private static string MissingCharacters(string source, Func<char, bool> hasCharacter)
    {
        var seen = new HashSet<char>();
        var missing = new StringBuilder();

        foreach (var character in source)
        {
            if (IsInvisible(character) || !seen.Add(character))
            {
                continue;
            }

            if (!hasCharacter(character))
            {
                missing.Append(character);
            }
        }

        return missing.ToString();
    }

    private static bool IsInvisible(char character)
    {
        if (char.IsControl(character))
        {
            return true;
        }

        // TMP replaces <sprite> tags with private-use code points that are
        // rendered by a sprite asset rather than by a font.
        if (character >= '\uE000' && character <= '\uF8FF')
        {
            return true;
        }

        return character == '\u200B' || character == '\uFEFF' || character == '\u00AD';
    }
}
