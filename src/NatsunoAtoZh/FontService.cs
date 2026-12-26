using System;
using System.Collections.Generic;
using BepInEx.Logging;
using TMPro;
using UnityEngine;

namespace NatsunoAtoZh;

internal sealed class FontService
{
    private const float RetryIntervalSeconds = 5f;
    private const string FallbackRequiredChars =
        "夏之痕们这说时为爱岁现实乐见问题认识让给吗呢嗯啦♡・";

    private readonly ManualLogSource _log;
    private readonly string _pluginDir;
    private readonly string _overridePath;
    private readonly Dictionary<int, TmpBinding> _tmpBindings = new Dictionary<int, TmpBinding>();

    private TMP_FontAsset _tmpFont;
    private string _requiredChars;
    private float _lastAttempt = -9999f;
    private bool _attempted;
    private bool _globalRegistered;
    private bool _allFontsRegistered;
    private bool _warnedTmpSwitch;
    private bool _warnedFieldSwitch;

    private sealed class TmpBinding
    {
        public TMP_Text Owner;
        public TMP_FontAsset Font;
        public Material Material;
    }

    public FontService(ManualLogSource log, string pluginDir, string overridePath)
    {
        _log = log;
        _pluginDir = pluginDir;
        _overridePath = overridePath;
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
                requiredChars = TranslationStore.CollectTranslationCharacters();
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

    /// <summary>
    /// Assign the built-in font to translated Chinese text or restore the game's
    /// original font for Japanese text. Returns true when the component changed.
    /// </summary>
    public bool ApplyTmpFont(TMP_Text text, bool chinese, bool refresh)
    {
        if (text == null || _tmpFont == null)
        {
            return false;
        }

        var changed = false;
        try
        {
            var asset = _tmpFont;
            var assetMaterial = asset.material;
            var currentFont = text.font;
            var currentMaterial = text.fontSharedMaterial;

            if (chinese)
            {
                var fontDifferent = currentFont == null ||
                                    currentFont.GetInstanceID() != asset.GetInstanceID();
                var materialDifferent = assetMaterial != null &&
                                        (currentMaterial == null ||
                                         currentMaterial.GetInstanceID() != assetMaterial.GetInstanceID());
                if (!fontDifferent && !materialDifferent)
                {
                    return false;
                }

                if (fontDifferent)
                {
                    _tmpBindings[text.GetInstanceID()] = new TmpBinding
                    {
                        Owner = text,
                        Font = currentFont,
                        Material = currentMaterial,
                    };
                    text.font = asset;
                }

                if (assetMaterial != null)
                {
                    text.fontSharedMaterial = assetMaterial;
                }

                changed = true;
            }
            else
            {
                var id = text.GetInstanceID();
                if (_tmpBindings.TryGetValue(id, out var binding))
                {
                    var stillChinese = currentFont != null &&
                                       currentFont.GetInstanceID() == asset.GetInstanceID();
                    if (stillChinese)
                    {
                        if (binding.Font != null)
                        {
                            text.font = binding.Font;
                        }

                        if (binding.Material != null)
                        {
                            text.fontSharedMaterial = binding.Material;
                        }

                        changed = true;
                    }

                    _tmpBindings.Remove(id);
                }

                if (text.font != null &&
                    FontRegistry.EnsureFallback(text.font, asset, _log))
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

    public bool ApplyFieldFont(PixelCrushers.UITextField field, bool chinese)
    {
        if (field == null)
        {
            return false;
        }

        var changed = false;
        try
        {
            var tmp = field.textMeshProUGUI;
            if (tmp != null)
            {
                changed |= ApplyTmpFont(tmp, chinese, false);
            }
        }
        catch (Exception e)
        {
            if (!_warnedFieldSwitch)
            {
                _warnedFieldSwitch = true;
                FontDiagnostics.Warn("UITextField TMP font switch failed: " + e.Message);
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

    private static void MarkTmpDirty(TMP_Text text)
    {
        try
        {
            text.havePropertiesChanged = true;
            text.SetVerticesDirty();
            text.SetLayoutDirty();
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

    public void PruneBindings()
    {
        PruneTmpBindings();
    }

    private void PruneTmpBindings()
    {
        List<int> dead = null;
        foreach (var pair in _tmpBindings)
        {
            if (pair.Value.Owner == null)
            {
                dead ??= new List<int>();
                dead.Add(pair.Key);
            }
        }

        if (dead == null)
        {
            return;
        }

        foreach (var id in dead)
        {
            _tmpBindings.Remove(id);
        }
    }

}
