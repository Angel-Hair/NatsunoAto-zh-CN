using System;
using BepInEx.Logging;
using TMPro;
using UnityEngine;

namespace NatsunoAtoZh;

internal static class FontRegistry
{
    private static bool _warnedGlobal;
    private static bool _warnedPerFont;

    public static bool RegisterGlobal(TMP_FontAsset asset, ManualLogSource log)
    {
        if (asset == null)
        {
            return false;
        }

        try
        {
            var settings = TMP_Settings.GetSettings();
            if (settings == null)
            {
                return false;
            }

            var list = TMP_Settings.fallbackFontAssets;
            if (list == null)
            {
                list = new Il2CppSystem.Collections.Generic.List<TMP_FontAsset>();
                settings.m_fallbackFontAssets = list;
            }

            if (!list.Contains(asset))
            {
                list.Add(asset);
            }

            return true;
        }
        catch (Exception e)
        {
            if (!_warnedGlobal)
            {
                _warnedGlobal = true;
                log?.LogWarning("Could not register global TMP fallback: " + e.Message);
            }

            return false;
        }
    }

    public static bool EnsureFallback(TMP_FontAsset font, TMP_FontAsset asset, ManualLogSource log)
    {
        if (font == null || asset == null ||
            font.GetInstanceID() == asset.GetInstanceID())
        {
            return false;
        }

        try
        {
            var list = font.fallbackFontAssetTable;
            if (list == null)
            {
                list = new Il2CppSystem.Collections.Generic.List<TMP_FontAsset>();
                font.fallbackFontAssetTable = list;
            }

            if (!list.Contains(asset))
            {
                list.Add(asset);
                return true;
            }
        }
        catch (Exception e)
        {
            if (!_warnedPerFont)
            {
                _warnedPerFont = true;
                log?.LogWarning("Could not register per-font TMP fallback: " + e.Message);
            }
        }

        return false;
    }

    public static int RegisterAllFonts(TMP_FontAsset asset, ManualLogSource log)
    {
        if (asset == null)
        {
            return 0;
        }

        var added = 0;
        try
        {
            var fonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            foreach (var font in fonts)
            {
                if (font != null && EnsureFallback(font, asset, log))
                {
                    added++;
                }
            }
        }
        catch (Exception e)
        {
            if (!_warnedPerFont)
            {
                _warnedPerFont = true;
                log?.LogWarning("Could not enumerate TMP fonts: " + e.Message);
            }
        }

        return added;
    }
}
