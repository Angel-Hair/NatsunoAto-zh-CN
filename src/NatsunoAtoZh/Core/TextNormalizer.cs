using System;
using System.Collections.Generic;
using System.Text;

namespace NatsunoAtoZh;

internal static class TextNormalizer
{
    public static List<string> LookupVariants(string input)
    {
        var variants = new List<string>(4);
        AddVariant(variants, input);
        if (input.IndexOf('\r') >= 0)
        {
            var lf = input.Replace("\r\n", "\n").Replace('\r', '\n');
            AddVariant(variants, lf);
        }

        AddVariant(variants, input.Trim());

        var stripped = StripInvisible(input);
        if (!ReferenceEquals(stripped, input))
        {
            AddVariant(variants, stripped);
            if (stripped.IndexOf('\r') >= 0)
            {
                AddVariant(variants, stripped.Replace("\r\n", "\n").Replace('\r', '\n'));
            }

            AddVariant(variants, stripped.Trim());
        }

        return variants;
    }

    private static string StripInvisible(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        StringBuilder builder = null;
        for (var i = 0; i < value.Length; i++)
        {
            var character = value[i];
            if (!IsInvisibleForLookup(character))
            {
                builder?.Append(character);
                continue;
            }

            if (builder == null)
            {
                builder = new StringBuilder(value.Length);
                builder.Append(value, 0, i);
            }
        }

        return builder?.ToString() ?? value;
    }

    private static bool IsInvisibleForLookup(char character)
    {
        return character == '\u200B' ||
               character == '\u200C' ||
               character == '\u200D' ||
               character == '\u2060' ||
               character == '\uFEFF' ||
               character == '\u00AD';
    }

    private static void AddVariant(List<string> variants, string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        for (var i = 0; i < variants.Count; i++)
        {
            if (string.Equals(variants[i], value, StringComparison.Ordinal))
            {
                return;
            }
        }

        variants.Add(value);
    }
}
