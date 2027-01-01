using System;
using System.Collections.Generic;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NatsunoAtoZh;

internal sealed class FontService
{
    private const float RetryIntervalSeconds = 5f;
    private const string FallbackRequiredChars =
        "夏之痕们这说时为爱岁现实乐见问题认识让给吗呢嗯啦♡・";

    private readonly ManualLogSource _log;
    private readonly string _pluginDir;
    private readonly string _overridePath;
    private readonly TranslationCatalog _catalog;
    private readonly Dictionary<string, TMP_FontAsset> _metricVariants =
        new Dictionary<string, TMP_FontAsset>(StringComparer.Ordinal);
    private readonly Dictionary<int, TMP_FontAsset> _variantByOriginalId =
        new Dictionary<int, TMP_FontAsset>();
    private readonly HashSet<int> _chineseFontIds = new HashSet<int>();

    private TMP_FontAsset _tmpFont;
    private Font _sourceFont;
    private string _sourceLabel;
    private FontVerticalMetrics _baseMetrics;
    private bool _hasBaseMetrics;
    private string _baseMetricsSignature;
    private string _requiredChars;
    private float _lastAttempt = -9999f;
    private bool _attempted;
    private bool _globalRegistered;
    private bool _allFontsRegistered;
    private bool _warnedTmpSwitch;
    private bool _warnedRebuildSwitch;
    private bool _warnedVariantLimit;
    private const int MaxMetricVariants = 8;

    public FontService(
        ManualLogSource log,
        string pluginDir,
        string overridePath,
        TranslationCatalog catalog)
    {
        _log = log;
        _pluginDir = pluginDir;
        _overridePath = overridePath;
        _catalog = catalog;
    }

    public bool IsReady => _tmpFont != null;

    public TMP_FontAsset TmpFont => _tmpFont;

    public bool TryInitialize()
    {
        if (_tmpFont != null)
        {
            EnsureRegistered();
            return true;
        }

        var now = Time.realtimeSinceStartup;
        if (_attempted && now - _lastAttempt < RetryIntervalSeconds)
        {
            return false;
        }

        _attempted = true;
        _lastAttempt = now;

        try
        {
            var requiredChars = _requiredChars;
            if (string.IsNullOrEmpty(requiredChars))
            {
                requiredChars = _catalog?.CollectTranslationCharacters() ?? string.Empty;
                if (string.IsNullOrEmpty(requiredChars))
                {
                    requiredChars = FallbackRequiredChars;
                }

                _requiredChars = requiredChars;
            }

            var resolver = new FontSourceResolver(_log, _pluginDir, _overridePath);
            FontCandidate chosen = null;
            TMP_FontAsset asset = null;

            foreach (var candidate in resolver.Enumerate())
            {
                if (!TmpFontFactory.TryCreate(candidate.Font, candidate.Label, _log, out asset))
                {
                    asset = null;
                    continue;
                }

                if (candidate.Kind != FontSourceKind.Bundled)
                {
                    var coverageChecked = FontCoverage.TryFindMissing(
                        asset, requiredChars, out var missing);
                    if (coverageChecked && !string.IsNullOrEmpty(missing))
                    {
                        FontDiagnostics.Warn(
                            "Rejected font " + candidate.Label + ": missing " +
                            missing.Length + " required character(s) " +
                            FontDiagnostics.FormatCodepoints(missing));
                        asset = null;
                        continue;
                    }

                    if (!coverageChecked)
                    {
                        FontDiagnostics.Warn(
                            "Font coverage validation unavailable for " + candidate.Label +
                            "; falling back to the TMP probe.");
                    }
                }

                chosen = candidate;
                break;
            }

            if (asset == null || chosen == null)
            {
                FontDiagnostics.Warn(
                    "No usable Chinese font found. Install Microsoft YaHei/SimHei or put " +
                    "NotoSansSC-Regular.ttf under the plugin fonts folder.");
                return false;
            }

            _tmpFont = asset;
            _globalRegistered = false;
            _allFontsRegistered = false;
            _sourceFont = chosen.Font;
            _sourceLabel = chosen.Label;
            _chineseFontIds.Add(asset.GetInstanceID());
            _hasBaseMetrics = TryReadMetrics(asset, out _baseMetrics);
            _baseMetricsSignature = _hasBaseMetrics ? _baseMetrics.Signature() : null;

            FontDiagnostics.Info(
                "Selected Chinese font " + chosen.Label +
                " (requiredChars=" + requiredChars.Length + ")");
            EnsureRegistered();
            return true;
        }
        catch (Exception e)
        {
            FontDiagnostics.Warn("Font initialization failed: " + e);
            return false;
        }
    }

    public void EnsureRegistered()
    {
        if (_tmpFont == null)
        {
            return;
        }

        if (!_globalRegistered)
        {
            _globalRegistered = FontRegistry.RegisterGlobal(_tmpFont, _log);
        }

        if (_globalRegistered && !_allFontsRegistered)
        {
            var added = FontRegistry.RegisterAllFonts(_tmpFont, _log);
            _allFontsRegistered = true;
            FontDiagnostics.Debug("Registered Chinese fallback on existing TMP fonts: " + added);
        }
    }

    private static bool TryReadMetrics(TMP_FontAsset font, out FontVerticalMetrics metrics)
    {
        metrics = default;
        if (font == null)
        {
            return false;
        }

        try
        {
            var info = font.faceInfo;
            return FontVerticalMetrics.TryNormalize(
                info.lineHeight,
                info.ascentLine,
                info.descentLine,
                info.capLine,
                info.meanLine,
                info.baseline,
                info.superscriptOffset,
                info.superscriptSize,
                info.subscriptOffset,
                info.subscriptSize,
                info.underlineOffset,
                info.underlineThickness,
                info.strikethroughOffset,
                info.pointSize,
                info.scale,
                out metrics);
        }
        catch
        {
            return false;
        }
    }

    private static bool ApplyMetrics(TMP_FontAsset font, FontVerticalMetrics metrics)
    {
        if (font == null)
        {
            return false;
        }

        try
        {
            var info = font.faceInfo;
            var scaled = metrics.ScaleFor(info.pointSize, info.scale);
            info.lineHeight = scaled.LineHeight;
            info.ascentLine = scaled.AscentLine;
            info.descentLine = scaled.DescentLine;
            info.capLine = scaled.CapLine;
            info.meanLine = scaled.MeanLine;
            info.baseline = scaled.Baseline;
            info.superscriptOffset = scaled.SuperscriptOffset;
            info.superscriptSize = scaled.SuperscriptSize;
            info.subscriptOffset = scaled.SubscriptOffset;
            info.subscriptSize = scaled.SubscriptSize;
            info.underlineOffset = scaled.UnderlineOffset;
            info.underlineThickness = scaled.UnderlineThickness;
            info.strikethroughOffset = scaled.StrikethroughOffset;
            font.faceInfo = info;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool IsChineseFont(TMP_FontAsset font)
    {
        if (font == null)
        {
            return false;
        }

        try
        {
            return _chineseFontIds.Contains(font.GetInstanceID());
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Pick the Chinese TMP font variant whose normalized vertical metrics
    /// match the original game font. Variants are created lazily from the
    /// selected Chinese source font and cached by normalized metrics.
    /// </summary>
    private bool TryResolveChineseFont(
        TMP_FontAsset originalFont,
        bool allowCreate,
        out TMP_FontAsset font)
    {
        font = _tmpFont;
        if (_tmpFont == null)
        {
            return false;
        }

        if (originalFont == null)
        {
            return true;
        }

        int originalId;
        try
        {
            originalId = originalFont.GetInstanceID();
        }
        catch
        {
            return true;
        }

        if (originalId == _tmpFont.GetInstanceID())
        {
            return true;
        }

        if (IsChineseFont(originalFont))
        {
            font = originalFont;
            return true;
        }

        if (_variantByOriginalId.TryGetValue(originalId, out var cached))
        {
            font = cached;
            return true;
        }

        if (!TryReadMetrics(originalFont, out var metrics))
        {
            return true;
        }

        var signature = metrics.Signature();
        if (!string.IsNullOrEmpty(_baseMetricsSignature) &&
            string.Equals(signature, _baseMetricsSignature, StringComparison.Ordinal))
        {
            _variantByOriginalId[originalId] = _tmpFont;
            return true;
        }

        if (_metricVariants.TryGetValue(signature, out var existing))
        {
            _variantByOriginalId[originalId] = existing;
            font = existing;
            return true;
        }

        if (!allowCreate)
        {
            return false;
        }

        if (_sourceFont == null || _metricVariants.Count >= MaxMetricVariants)
        {
            if (!_warnedVariantLimit)
            {
                _warnedVariantLimit = true;
                FontDiagnostics.Warn(
                    "Vertical-metrics font variant limit reached; falling back to the base Chinese font.");
            }

            _metricVariants[signature] = _tmpFont;
            _variantByOriginalId[originalId] = _tmpFont;
            return true;
        }

        var originalName = "font";
        try
        {
            originalName = originalFont.name;
        }
        catch
        {
            // Diagnostics only.
        }

        var variantName = "NatsunoAtoZh Chinese (" + originalName + ")";
        if (TmpFontFactory.TryCreate(
                _sourceFont, _sourceLabel, _log, out var variant, variantName) &&
            ApplyMetrics(variant, metrics))
        {
            _chineseFontIds.Add(variant.GetInstanceID());
            _metricVariants[signature] = variant;
            _variantByOriginalId[originalId] = variant;
            FontDiagnostics.Info(
                "Created metric-matched Chinese font variant for " + originalName +
                " (normalized lineHeight=" + metrics.LineHeight.ToString("F4") + ")");
            font = variant;
            return true;
        }

        FontDiagnostics.Warn(
            "Could not create metric-matched Chinese font variant for " +
            originalName + "; using the base Chinese font.");
        _metricVariants[signature] = _tmpFont;
        _variantByOriginalId[originalId] = _tmpFont;
        return true;
    }

    /// <summary>
    /// Query whether applying the requested font plan would change the TMP
    /// component. Mirrors the early-return conditions of ApplyTmpFont without
    /// mutating anything, so the pipeline can defer changes that would occur
    /// while CanvasUpdateRegistry is rebuilding graphics.
    /// </summary>
    public bool WouldChangeFont(
        TMP_Text text,
        ComponentTextState state,
        bool chinese)
    {
        if (text == null || state == null || _tmpFont == null)
        {
            return false;
        }

        try
        {
            var currentFont = text.font;
            var currentMaterial = text.fontSharedMaterial;
            if (chinese)
            {
                var originalFont = state.HasFontBinding
                    ? state.OriginalFont
                    : currentFont;
                if (!TryResolveChineseFont(originalFont, allowCreate: false, out var asset))
                {
                    return true;
                }

                if (asset == null)
                {
                    return false;
                }

                var fontDifferent = currentFont == null ||
                                    currentFont.GetInstanceID() != asset.GetInstanceID();
                var assetMaterial = asset.material;
                var materialDifferent = assetMaterial != null &&
                                        (currentMaterial == null ||
                                         currentMaterial.GetInstanceID() != assetMaterial.GetInstanceID());
                return fontDifferent || materialDifferent;
            }

            return state.HasFontBinding &&
                   currentFont != null &&
                   IsChineseFont(currentFont);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Assign the built-in font when the resolved text needs Han glyphs, or
    /// restore the game's original font otherwise. The original font/material
    /// binding lives in the component state, not in a second registry.
    /// </summary>
    public bool ApplyTmpFont(
        TMP_Text text,
        ComponentTextState state,
        bool chinese,
        bool refresh)
    {
        if (text == null || state == null || _tmpFont == null)
        {
            return false;
        }

        if (CanvasUpdateRegistry.IsRebuildingGraphics())
        {
            if (!_warnedRebuildSwitch)
            {
                _warnedRebuildSwitch = true;
                FontDiagnostics.Warn(
                    "Refused to switch TMP font while Canvas graphics rebuild is active.");
            }

            return false;
        }

        var changed = false;
        try
        {
            var currentFont = text.font;
            var currentMaterial = text.fontSharedMaterial;

            if (chinese)
            {
                var originalFont = state.HasFontBinding
                    ? state.OriginalFont
                    : currentFont;
                if (!TryResolveChineseFont(originalFont, allowCreate: true, out var asset) ||
                    asset == null)
                {
                    asset = _tmpFont;
                }

                var assetMaterial = asset.material;
                var fontDifferent = currentFont == null ||
                                    currentFont.GetInstanceID() != asset.GetInstanceID();
                var materialDifferent = assetMaterial != null &&
                                        (currentMaterial == null ||
                                         currentMaterial.GetInstanceID() != assetMaterial.GetInstanceID());
                if (!fontDifferent && !materialDifferent)
                {
                    if (state.HasFontBinding)
                    {
                        state.AppliedChineseFont = asset;
                    }

                    return false;
                }

                if (fontDifferent)
                {
                    if (!state.HasFontBinding && !IsChineseFont(currentFont))
                    {
                        state.OriginalFont = currentFont;
                        state.OriginalMaterial = currentMaterial;
                        state.HasFontBinding = true;
                    }

                    if (state.HasFontBinding)
                    {
                        state.AppliedChineseFont = asset;
                    }

                    text.font = asset;
                }
                else if (state.HasFontBinding)
                {
                    state.AppliedChineseFont = asset;
                }

                if (assetMaterial != null)
                {
                    text.fontSharedMaterial = assetMaterial;
                }

                changed = true;
            }
            else
            {
                if (state.HasFontBinding)
                {
                    var stillChinese = currentFont != null &&
                                       IsChineseFont(currentFont);
                    if (stillChinese)
                    {
                        if (state.OriginalFont != null)
                        {
                            text.font = state.OriginalFont;
                        }

                        if (state.OriginalMaterial != null)
                        {
                            text.fontSharedMaterial = state.OriginalMaterial;
                        }

                        changed = true;
                    }

                    state.ClearFontBinding();
                }

                if (text.font != null &&
                    FontRegistry.EnsureFallback(text.font, _tmpFont, _log))
                {
                    changed = true;
                }
            }

            if (changed)
            {
                MarkTmpDirty(text);
                if (refresh)
                {
                    RefreshTmp(text);
                }

                FontDiagnostics.Debug(
                    (chinese ? "Chinese" : "Original") + " font applied to " +
                    text.GetType().Name + " #" + text.GetInstanceID());
            }
        }
        catch (Exception e)
        {
            if (!_warnedTmpSwitch)
            {
                _warnedTmpSwitch = true;
                FontDiagnostics.Warn("TMP font switch failed: " + e.Message);
            }
        }

        return changed;
    }

    public void RefreshTmp(TMP_Text text)
    {
        if (text == null)
        {
            return;
        }

        try
        {
            text.havePropertiesChanged = true;
            text.SetVerticesDirty();
            text.SetLayoutDirty();
            if (text.gameObject.activeInHierarchy)
            {
                text.ForceMeshUpdate(true, true);
            }
        }
        catch (Exception e)
        {
            FontDiagnostics.Debug("TMP refresh failed: " + e.Message);
        }
    }

    /// <summary>
    /// Explicitly mark the renderer material dirty. Only valid outside a
    /// Canvas graphics rebuild; TMP silently ignores the request otherwise.
    /// </summary>
    public void MarkMaterialDirty(TMP_Text text)
    {
        if (text == null || CanvasUpdateRegistry.IsRebuildingGraphics())
        {
            return;
        }

        try
        {
            text.SetMaterialDirty();
        }
        catch
        {
            // The component may be mid-destruction.
        }
    }

    private static void MarkTmpDirty(TMP_Text text)
    {
        try
        {
            text.havePropertiesChanged = true;
            text.SetVerticesDirty();
            text.SetLayoutDirty();
            text.SetMaterialDirty();
        }
        catch
        {
            // The component may be mid-destruction; the next sweep retries.
        }
    }

    public void VerifyTmp(TMP_Text text)
    {
        if (text == null)
        {
            return;
        }

        string missing;
        try
        {
            missing = GlyphVerifier.FindMissing(text);
        }
        catch
        {
            return;
        }

        if (!string.IsNullOrEmpty(missing))
        {
            string source = null;
            try
            {
                source = text.text;
            }
            catch
            {
                // Diagnostics only.
            }

            FontDiagnostics.ReportMissing("tmp", missing, source, text);
        }
    }

}
