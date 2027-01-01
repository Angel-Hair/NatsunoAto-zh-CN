using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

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

/// <summary>
/// The single runtime path for resolving, writing, font switching, refreshing,
/// verifying and dumping tracked text components.
/// </summary>
internal sealed class TextPipeline
{
    private readonly TextResolver _resolver;
    private readonly ComponentStateStore _states;
    private readonly FontService _fonts;
    private readonly TranslationCatalog _catalog;
    private readonly RuntimeOutputRegistry _runtimeOutputs;

    public TextPipeline(
        TextResolver resolver,
        ComponentStateStore states,
        FontService fonts,
        TranslationCatalog catalog,
        RuntimeOutputRegistry runtimeOutputs)
    {
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _states = states ?? throw new ArgumentNullException(nameof(states));
        _fonts = fonts;
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _runtimeOutputs = runtimeOutputs ?? throw new ArgumentNullException(nameof(runtimeOutputs));
    }

    private static bool IsEnabled => Plugin.Enabled != null && Plugin.Enabled.Value;

    public void ApplyParse(TMP_Text text)
    {
        ApplyTmp(text, "parse", refresh: false, TmpVerifyMode.None, dump: false);
    }

    public void ApplyOnEnable(TMP_Text text)
    {
        ApplyTmp(text, "onenable", refresh: true, TmpVerifyMode.ChineseOnly, dump: true);
    }

    public void ApplySweep(TMP_Text text)
    {
        ApplyTmp(text, "sweep", refresh: true, TmpVerifyMode.ChineseOrDebug, dump: true);
    }

    private void ApplyTmp(
        TMP_Text text,
        string origin,
        bool refresh,
        TmpVerifyMode verify,
        bool dump)
    {
        if (!IsEnabled || Guard.InTranslation || text == null)
        {
            return;
        }

        var state = _states.Get(text);
        if (state == null)
        {
            return;
        }

        var current = text.text;
        if (string.IsNullOrEmpty(current))
        {
            state.LastOutput = null;
            return;
        }

        var resolution = _resolver.Resolve(current, MatchPolicy.Full, state.LastOutput);
        var textChanged = resolution.Changed;
        if (textChanged)
        {
            WriteTmpText(text, resolution.Output);
            TextDiagnostics.Translation(origin, text, resolution);
        }

        RegisterRuntimeOutput(resolution);
        UpdateState(state, resolution);

        var needsChineseFont = TextPolicies.NeedsChineseFont(resolution);
        var fontChanged = _fonts != null &&
                          _fonts.ApplyTmpFont(text, state, needsChineseFont, false);
        if (refresh && (textChanged || fontChanged))
        {
            _fonts?.RefreshTmp(text);
        }

        if (_fonts != null &&
            _fonts.IsReady &&
            ShouldVerify(verify, needsChineseFont))
        {
            _fonts.VerifyTmp(text);
        }

        if (dump && TextPolicies.ShouldDump(resolution))
        {
            Dumper.Dump(origin, resolution.Output);
        }
    }

    public void ApplySetText(TMP_Text text, ref string sourceText, string origin)
    {
        if (!IsEnabled || Guard.InTranslation || text == null ||
            sourceText == null)
        {
            return;
        }

        var state = _states.Get(text);
        if (state == null)
        {
            return;
        }

        if (sourceText.Length == 0)
        {
            state.LastOutput = null;
            return;
        }

        var resolution = _resolver.Resolve(
            sourceText, MatchPolicy.SetText, state.LastOutput);
        if (resolution.Changed)
        {
            sourceText = resolution.Output;
            TextDiagnostics.Translation(origin, text, resolution);
        }

        RegisterRuntimeOutput(resolution);
        UpdateState(state, resolution);

        var needsChineseFont = TextPolicies.NeedsChineseFont(resolution);
        if (_fonts != null && (needsChineseFont || state.HasFontBinding))
        {
            _fonts.ApplyTmpFont(text, state, needsChineseFont, false);
        }
    }

    public void ApplyDialogueField(PixelCrushers.UITextField field, ref string value)
    {
        if (!IsEnabled || Guard.InTranslation || field == null ||
            value == null)
        {
            return;
        }

        TMP_Text tmp = null;
        try
        {
            tmp = field.textMeshProUGUI;
        }
        catch
        {
            // The field may not expose a TMP child; textual translation still works.
        }

        var state = tmp != null ? _states.Get(tmp) : null;
        if (value.Length == 0)
        {
            if (state != null)
            {
                state.LastOutput = null;
            }

            return;
        }

        var resolution = _resolver.Resolve(
            value, MatchPolicy.Full, state?.LastOutput);
        if (resolution.Changed)
        {
            value = resolution.Output;
            TextDiagnostics.Translation("dialogue", tmp, resolution);
        }

        RegisterRuntimeOutput(resolution);
        if (state != null)
        {
            UpdateState(state, resolution);
        }

        var needsChineseFont = TextPolicies.NeedsChineseFont(resolution);
        if (_fonts != null && tmp != null && state != null &&
            (needsChineseFont || state.HasFontBinding))
        {
            _fonts.ApplyTmpFont(tmp, state, needsChineseFont, false);
        }
    }

    public void ApplyLegacySweep(Text text)
    {
        if (!IsEnabled || Guard.InTranslation || text == null)
        {
            return;
        }

        var state = _states.Get(text);
        if (state == null)
        {
            return;
        }

        var input = text.text;
        if (string.IsNullOrEmpty(input))
        {
            state.LastOutput = null;
            return;
        }

        var resolution = _resolver.Resolve(input, MatchPolicy.Full, state.LastOutput);
        if (resolution.Changed)
        {
            WriteLegacyText(text, resolution.Output);
            TextDiagnostics.Translation("ui-sweep", text, resolution);
        }

        RegisterRuntimeOutput(resolution);
        UpdateState(state, resolution);

        if (TextPolicies.ShouldDump(resolution))
        {
            Dumper.Dump("legacy-sweep", resolution.Output);
        }
    }

    private static void WriteTmpText(TMP_Text text, string value)
    {
        Guard.InTranslation = true;
        try
        {
            text.text = value;
        }
        finally
        {
            Guard.InTranslation = false;
        }
    }

    private static void WriteLegacyText(Text text, string value)
    {
        Guard.InTranslation = true;
        try
        {
            text.text = value;
        }
        finally
        {
            Guard.InTranslation = false;
        }
    }

    private static bool ShouldVerify(TmpVerifyMode mode, bool needsChineseFont)
    {
        return (mode != TmpVerifyMode.None && needsChineseFont) ||
               (mode == TmpVerifyMode.ChineseOrDebug && FontDiagnostics.DebugEnabled);
    }

    private void RegisterRuntimeOutput(TextResolution resolution)
    {
        if (TextPolicies.ShouldRegisterOutput(resolution) &&
            !_catalog.IsKnownOutput(resolution.Output))
        {
            _runtimeOutputs.Add(resolution.Output);
        }
    }

    private static void UpdateState(
        ComponentTextState state, TextResolution resolution)
    {
        switch (resolution.Kind)
        {
            case ResolutionKind.Translated:
            case ResolutionKind.KnownOutput:
                state.LastOutput = resolution.Output;
                break;
            case ResolutionKind.PartialOutput:
                // Keep the full output so a growing typewriter prefix is still
                // recognised on the next call.
                break;
            default:
                state.LastOutput = null;
                break;
        }
    }
}
