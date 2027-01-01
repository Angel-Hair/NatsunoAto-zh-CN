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
    private readonly DeferredQueue<TMP_Text> _deferred =
        new DeferredQueue<TMP_Text>(text => text.GetInstanceID());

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
        var needsChineseFont = TextPolicies.NeedsChineseFont(resolution);
        var rebuilding = CanvasUpdateRegistry.IsRebuildingGraphics();
        var wouldChangeFont = _fonts != null &&
                              _fonts.WouldChangeFont(text, state, needsChineseFont);
        var deferred = TextPolicies.ShouldDeferFontSwitch(rebuilding, wouldChangeFont);
        TextDiagnostics.Decision(origin, text, resolution, needsChineseFont, deferred);
        if (deferred)
        {
            _deferred.Enqueue(text);
            return;
        }

        var textChanged = resolution.Changed;
        if (textChanged)
        {
            WriteTmpText(text, resolution.Output);
        }

        RegisterRuntimeOutput(resolution);
        UpdateState(state, resolution);

        var fontChanged = false;
        if (_fonts != null && !rebuilding)
        {
            fontChanged = _fonts.ApplyTmpFont(text, state, needsChineseFont, false);
        }

        if (refresh && !rebuilding && (textChanged || fontChanged))
        {
            _fonts?.RefreshTmp(text);
        }

        if (_fonts != null &&
            !rebuilding &&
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
        var needsChineseFont = TextPolicies.NeedsChineseFont(resolution);
        var rebuilding = CanvasUpdateRegistry.IsRebuildingGraphics();
        var wouldChangeFont = _fonts != null &&
                              _fonts.WouldChangeFont(text, state, needsChineseFont);
        var deferredFont = TextPolicies.ShouldDeferFontSwitch(rebuilding, wouldChangeFont);
        TextDiagnostics.Decision(origin, text, resolution, needsChineseFont, deferredFont);
        if (resolution.Changed)
        {
            sourceText = resolution.Output;
        }

        RegisterRuntimeOutput(resolution);
        UpdateState(state, resolution);

        if (_fonts != null && (needsChineseFont || state.HasFontBinding))
        {
            if (deferredFont)
            {
                _deferred.Enqueue(text);
            }
            else if (!rebuilding)
            {
                _fonts.ApplyTmpFont(text, state, needsChineseFont, false);
            }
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
        var needsChineseFont = TextPolicies.NeedsChineseFont(resolution);
        var rebuilding = CanvasUpdateRegistry.IsRebuildingGraphics();
        var wouldChangeFont = _fonts != null && tmp != null && state != null &&
                              _fonts.WouldChangeFont(tmp, state, needsChineseFont);
        var deferredFont = TextPolicies.ShouldDeferFontSwitch(rebuilding, wouldChangeFont);
        TextDiagnostics.Decision("dialogue", tmp, resolution, needsChineseFont, deferredFont);
        if (resolution.Changed)
        {
            value = resolution.Output;
        }

        RegisterRuntimeOutput(resolution);
        if (state != null)
        {
            UpdateState(state, resolution);
        }

        if (_fonts != null && tmp != null && state != null &&
            (needsChineseFont || state.HasFontBinding))
        {
            if (deferredFont)
            {
                _deferred.Enqueue(tmp);
            }
            else if (!rebuilding)
            {
                _fonts.ApplyTmpFont(tmp, state, needsChineseFont, false);
            }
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
        TextDiagnostics.Decision(
            "ui-sweep", text, resolution, needsChineseFont: false, deferred: false);
        if (resolution.Changed)
        {
            WriteLegacyText(text, resolution.Output);
        }

        RegisterRuntimeOutput(resolution);
        UpdateState(state, resolution);

        if (TextPolicies.ShouldDump(resolution))
        {
            Dumper.Dump("legacy-sweep", resolution.Output);
        }
    }

    /// <summary>
    /// Re-apply text updates that were deferred because they would have
    /// switched the TMP font/material inside a Canvas graphics rebuild.
    /// Must be called from Update(), outside CanvasUpdateRegistry.PerformUpdate.
    /// </summary>
    public void ProcessDeferred()
    {
        if (!IsEnabled || Guard.InTranslation)
        {
            return;
        }

        if (_deferred.Count == 0 || CanvasUpdateRegistry.IsRebuildingGraphics())
        {
            return;
        }

        var targets = _deferred.Drain();
        foreach (var text in targets)
        {
            if (text == null || !text.isActiveAndEnabled)
            {
                continue;
            }

            try
            {
                ApplyTmp(
                    text,
                    "deferred",
                    refresh: true,
                    TmpVerifyMode.ChineseOrDebug,
                    dump: false);
                _fonts?.MarkMaterialDirty(text);
            }
            catch
            {
                // The component may be mid-destruction; the next sweep retries.
            }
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
