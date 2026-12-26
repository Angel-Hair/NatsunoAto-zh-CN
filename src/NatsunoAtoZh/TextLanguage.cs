using System;

namespace NatsunoAtoZh;

internal static class TextLanguage
{
    // Runtime UI sometimes prepends a fixed label to a translated hint, for
    // example LoadingScreenTipsDisplay renders "TIPS: " + LoadingTipsData.tips[i].
    private static readonly string[] DisplayPrefixes = { "TIPS: ", "TIPS:" };

    /// <summary>
    /// Resolve a displayed string through the translation table and classify it
    /// as Chinese (a translation we own) or Japanese (the game's original text).
    /// </summary>
    public static bool Resolve(string input, MatchMode mode, out string output, out bool chinese)
    {
        output = input;
        chinese = false;

        if (string.IsNullOrEmpty(input))
        {
            return false;
        }

        if (TranslationStore.IsIgnoredText(input))
        {
            return false;
        }

        if (TranslationStore.TryTranslate(input, mode, out var translated))
        {
            output = translated;
            chinese = true;
            return true;
        }

        // A translated string can be shown again without passing through the
        // translation path (for example after a Unity layout rebuild).
        if (TranslationStore.IsKnownTranslation(input))
        {
            chinese = true;
            return false;
        }

        foreach (var prefix in DisplayPrefixes)
        {
            if (input.Length <= prefix.Length ||
                !input.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var payload = input.Substring(prefix.Length);
            if (TranslationStore.TryTranslate(payload, mode, out var translatedPayload))
            {
                output = prefix + translatedPayload;
                chinese = true;
                return true;
            }

            if (TranslationStore.IsKnownTranslation(payload))
            {
                chinese = true;
                return false;
            }

            if (TranslationStore.IsKnownTranslationPrefix(payload))
            {
                chinese = true;
                return false;
            }
        }

        // Typewriters may expose a growing prefix of the final translated
        // string. Keep the Chinese font while that prefix is on screen.
        if (TranslationStore.IsKnownTranslationPrefix(input))
        {
            chinese = true;
        }

        return false;
    }
}
