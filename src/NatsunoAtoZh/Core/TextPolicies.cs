namespace NatsunoAtoZh;

internal static class TextPolicies
{
    public static bool NeedsChineseFont(TextResolution resolution)
    {
        return resolution.Recognized && TextScript.ContainsHan(resolution.Output);
    }

    public static bool ShouldDump(TextResolution resolution)
    {
        return resolution.Kind == ResolutionKind.Untranslated &&
               TextFilters.LooksJapanese(resolution.Output);
    }

    public static bool ShouldRegisterOutput(TextResolution resolution)
    {
        return resolution.Kind == ResolutionKind.Translated && resolution.Changed;
    }

    /// <summary>
    /// TMP ignores SetMaterialDirty/SetVerticesDirty while
    /// CanvasUpdateRegistry.IsRebuildingGraphics() is true. Any font or
    /// material change requested from inside that window must wait for the
    /// next frame.
    /// </summary>
    public static bool ShouldDeferFontSwitch(
        bool rebuildingGraphics, bool wouldChangeFont)
    {
        return rebuildingGraphics && wouldChangeFont;
    }
}
