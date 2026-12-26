using System;
using TMPro;

namespace NatsunoAtoZh;

internal static class Guard
{
    [ThreadStatic]
    public static bool InTranslation;
}

internal enum TmpVerifyMode
{
    None,
    ChineseOnly,
    ChineseOrDebug,
}

internal static class TextApplier
{
    /// <summary>
    /// Translate and apply a TMP text component. Callers choose which extra
    /// steps each hook needs; the current text is always re-read before
    /// writing so a prefix of a longer string is never translated from a
    /// partial typewriter value.
    /// </summary>
    public static void ApplyTmp(
        TMP_Text text,
        MatchMode mode,
        string origin,
        bool refresh,
        TmpVerifyMode verify,
        bool dump)
    {
        if (Guard.InTranslation || text == null ||
            Plugin.Enabled == null || !Plugin.Enabled.Value)
        {
            return;
        }

        var current = text.text;
        if (string.IsNullOrEmpty(current))
        {
            return;
        }

        var original = current;
        TextLanguage.Resolve(current, mode, out var translated, out var chinese);
        var textChanged = translated != current;
        if (textChanged)
        {
            Guard.InTranslation = true;
            try
            {
                text.text = translated;
            }
            finally
            {
                Guard.InTranslation = false;
            }

            TextDiagnostics.Translation(origin, text, original, translated);
        }

        var fonts = Plugin.Fonts;
        var fontChanged = fonts != null && fonts.ApplyTmpFont(text, chinese, false);
        if (refresh && (textChanged || fontChanged))
        {
            fonts?.RefreshTmp(text);
        }

        if (fonts != null && fonts.IsReady &&
            ((verify != TmpVerifyMode.None && chinese) ||
             (verify == TmpVerifyMode.ChineseOrDebug && FontDiagnostics.DebugEnabled)))
        {
            fonts.VerifyTmp(text);
        }

        if (dump && !chinese)
        {
            Dumper.Dump(origin, translated);
        }
    }

    /// <summary>
    /// Prefix hook for TMP_Text.SetText overloads. The value is translated by
    /// ref before the original method stores it; no refresh or dump is done
    /// here because the setter itself will schedule the layout.
    /// </summary>
    public static void ApplySetText(TMP_Text text, ref string sourceText, string origin)
    {
        if (Guard.InTranslation || sourceText == null ||
            Plugin.Enabled == null || !Plugin.Enabled.Value)
        {
            return;
        }

        if (string.IsNullOrEmpty(sourceText))
        {
            return;
        }

        var original = sourceText;
        TextLanguage.Resolve(sourceText, MatchMode.Setter, out var translated, out var chinese);
        if (translated != sourceText)
        {
            sourceText = translated;
            TextDiagnostics.Translation(origin, text, original, translated);
        }

        if (chinese)
        {
            Plugin.Fonts?.ApplyTmpFont(text, chinese, false);
        }
    }

    /// <summary>
    /// Prefix hook for PixelCrushers dialogue text fields (subtitles, menu
    /// buttons and speaker names). The value is passed by ref so the dialogue
    /// system stores the translated string directly.
    /// </summary>
    public static void ApplyFieldText(PixelCrushers.UITextField field, ref string value)
    {
        if (Guard.InTranslation || value == null ||
            Plugin.Enabled == null || !Plugin.Enabled.Value)
        {
            return;
        }

        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        TextLanguage.Resolve(value, MatchMode.Dialogue, out var translated, out var chinese);
        if (translated != value)
        {
            value = translated;
        }

        if (chinese)
        {
            Plugin.Fonts?.ApplyFieldFont(field, chinese);
        }
    }
}
