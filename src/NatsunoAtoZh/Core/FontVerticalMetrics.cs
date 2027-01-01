using System.Globalization;
using System.Text;

namespace NatsunoAtoZh;

/// <summary>
/// Vertical metrics of a TMP font, normalized by pointSize/scale so values
/// from fonts with different sampling sizes can be compared and transferred.
/// </summary>
internal readonly struct FontVerticalMetrics
{
    public FontVerticalMetrics(
        float lineHeight,
        float ascentLine,
        float descentLine,
        float capLine,
        float meanLine,
        float baseline,
        float superscriptOffset,
        float superscriptSize,
        float subscriptOffset,
        float subscriptSize,
        float underlineOffset,
        float underlineThickness,
        float strikethroughOffset)
    {
        LineHeight = lineHeight;
        AscentLine = ascentLine;
        DescentLine = descentLine;
        CapLine = capLine;
        MeanLine = meanLine;
        Baseline = baseline;
        SuperscriptOffset = superscriptOffset;
        SuperscriptSize = superscriptSize;
        SubscriptOffset = subscriptOffset;
        SubscriptSize = subscriptSize;
        UnderlineOffset = underlineOffset;
        UnderlineThickness = underlineThickness;
        StrikethroughOffset = strikethroughOffset;
    }

    public float LineHeight { get; }
    public float AscentLine { get; }
    public float DescentLine { get; }
    public float CapLine { get; }
    public float MeanLine { get; }
    public float Baseline { get; }
    public float SuperscriptOffset { get; }
    public float SuperscriptSize { get; }
    public float SubscriptOffset { get; }
    public float SubscriptSize { get; }
    public float UnderlineOffset { get; }
    public float UnderlineThickness { get; }
    public float StrikethroughOffset { get; }

    public static bool TryNormalize(
        float lineHeight,
        float ascentLine,
        float descentLine,
        float capLine,
        float meanLine,
        float baseline,
        float superscriptOffset,
        float superscriptSize,
        float subscriptOffset,
        float subscriptSize,
        float underlineOffset,
        float underlineThickness,
        float strikethroughOffset,
        float pointSize,
        float scale,
        out FontVerticalMetrics metrics)
    {
        metrics = default;
        if (!(pointSize > 0f) || !(scale > 0f) ||
            !IsFinite(lineHeight) || !IsFinite(ascentLine) ||
            !IsFinite(descentLine) || !IsFinite(capLine) ||
            !IsFinite(meanLine) || !IsFinite(baseline) ||
            !IsFinite(superscriptOffset) || !IsFinite(superscriptSize) ||
            !IsFinite(subscriptOffset) || !IsFinite(subscriptSize) ||
            !IsFinite(underlineOffset) || !IsFinite(underlineThickness) ||
            !IsFinite(strikethroughOffset))
        {
            return false;
        }

        var factor = scale / pointSize;
        metrics = new FontVerticalMetrics(
            lineHeight * factor,
            ascentLine * factor,
            descentLine * factor,
            capLine * factor,
            meanLine * factor,
            baseline * factor,
            superscriptOffset * factor,
            superscriptSize * factor,
            subscriptOffset * factor,
            subscriptSize * factor,
            underlineOffset * factor,
            underlineThickness * factor,
            strikethroughOffset * factor);
        return true;
    }

    public FontVerticalMetrics ScaleFor(float pointSize, float scale)
    {
        if (!(pointSize > 0f) || !(scale > 0f))
        {
            return this;
        }

        var factor = pointSize / scale;
        return new FontVerticalMetrics(
            LineHeight * factor,
            AscentLine * factor,
            DescentLine * factor,
            CapLine * factor,
            MeanLine * factor,
            Baseline * factor,
            SuperscriptOffset * factor,
            SuperscriptSize * factor,
            SubscriptOffset * factor,
            SubscriptSize * factor,
            UnderlineOffset * factor,
            UnderlineThickness * factor,
            StrikethroughOffset * factor);
    }

    public string Signature()
    {
        var builder = new StringBuilder(180);
        Append(builder, LineHeight);
        Append(builder, AscentLine);
        Append(builder, DescentLine);
        Append(builder, CapLine);
        Append(builder, MeanLine);
        Append(builder, Baseline);
        Append(builder, SuperscriptOffset);
        Append(builder, SuperscriptSize);
        Append(builder, SubscriptOffset);
        Append(builder, SubscriptSize);
        Append(builder, UnderlineOffset);
        Append(builder, UnderlineThickness);
        Append(builder, StrikethroughOffset);
        return builder.ToString();
    }

    private static void Append(StringBuilder builder, float value)
    {
        if (builder.Length > 0)
        {
            builder.Append('|');
        }

        builder.Append(value.ToString("F6", CultureInfo.InvariantCulture));
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
