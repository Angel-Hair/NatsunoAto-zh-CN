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
}
