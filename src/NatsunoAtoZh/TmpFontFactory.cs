using System;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace NatsunoAtoZh;

internal static class TmpFontFactory
{
    private const int SamplingPointSize = 48;
    private const int AtlasPadding = 5;
    private const int AtlasSize = 2048;
    private const string Probe = "夏之痕们这说时";

    public static bool TryCreate(
        Font sourceFont,
        string label,
        ManualLogSource log,
        out TMP_FontAsset asset,
        string assetName = null)
    {
        asset = null;
        if (sourceFont == null)
        {
            return false;
        }

        try
        {
            asset = TMP_FontAsset.CreateFontAsset(
                sourceFont,
                SamplingPointSize,
                AtlasPadding,
                GlyphRenderMode.SDFAA,
                AtlasSize,
                AtlasSize,
                AtlasPopulationMode.Dynamic,
                true);

            if (asset == null)
            {
                FontDiagnostics.Debug("CreateFontAsset returned null for " + label);
                return false;
            }

            asset.name = string.IsNullOrEmpty(assetName)
                ? "NatsunoAtoZh Chinese"
                : assetName;
            asset.atlasPopulationMode = AtlasPopulationMode.Dynamic;
            asset.isMultiAtlasTexturesEnabled = true;
            asset.hideFlags = HideFlags.DontUnloadUnusedAsset;
            sourceFont.hideFlags = HideFlags.DontUnloadUnusedAsset;

            var added = false;
            try
            {
                added = asset.TryAddCharacters(Probe, false);
            }
            catch (Exception e)
            {
                FontDiagnostics.Warn("TMP font probe failed for " + label + ": " + e.Message);
            }

            if (!added)
            {
                foreach (var character in Probe)
                {
                    var hasCharacter = false;
                    try
                    {
                        hasCharacter = asset.HasCharacter(character, false, false);
                    }
                    catch
                    {
                        // Treated as missing below.
                    }

                    if (!hasCharacter)
                    {
                        FontDiagnostics.Warn(
                            "Rejected TMP font from " + label + ": probe glyph missing " +
                            FontDiagnostics.FormatCodepoints(character.ToString()) +
                            " (added=" + added + ")");
                        asset = null;
                        return false;
                    }
                }
            }

            if (asset.material == null)
            {
                FontDiagnostics.Warn("Rejected TMP font from " + label + ": no material");
                asset = null;
                return false;
            }

            KeepAlive(asset);
            FontDiagnostics.Info("TMP font created from " + label + " (probe OK, added=" + added + ")");
            return true;
        }
        catch (Exception e)
        {
            FontDiagnostics.Warn("TMP font creation failed for " + label + ": " + e);
            asset = null;
            return false;
        }
    }

    private static void KeepAlive(TMP_FontAsset asset)
    {
        try
        {
            var material = asset.material;
            if (material != null)
            {
                material.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            }
        }
        catch
        {
            // Best effort only.
        }

        try
        {
            var textures = asset.atlasTextures;
            if (textures != null)
            {
                for (var i = 0; i < textures.Length; i++)
                {
                    var texture = textures[i];
                    if (texture != null)
                    {
                        texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                    }
                }
            }
        }
        catch
        {
            // Best effort only.
        }
    }
}
