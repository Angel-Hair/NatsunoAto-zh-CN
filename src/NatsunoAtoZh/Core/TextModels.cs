using System;

namespace NatsunoAtoZh;

internal enum ResolutionKind
{
    Ignored,
    Translated,
    KnownOutput,
    PartialOutput,
    Untranslated,
}

internal enum MatchRule
{
    None,
    Exact,
    Alias,
    Template,
    Meal,
    Composition,
    Tips,
}

internal readonly struct TextResolution
{
    public TextResolution(
        string input,
        string output,
        ResolutionKind kind,
        MatchRule rule = MatchRule.None,
        string entryId = null)
    {
        Input = input ?? string.Empty;
        Output = output ?? input ?? string.Empty;
        Kind = kind;
        Rule = rule;
        EntryId = entryId;
    }

    public string Input { get; }

    public string Output { get; }

    public ResolutionKind Kind { get; }

    public MatchRule Rule { get; }

    public string EntryId { get; }

    public bool Changed => !string.Equals(Input, Output, StringComparison.Ordinal);

    public bool Recognized =>
        Kind == ResolutionKind.Translated ||
        Kind == ResolutionKind.KnownOutput ||
        Kind == ResolutionKind.PartialOutput;
}

internal readonly struct MatchPolicy
{
    public MatchPolicy(
        bool allowTemplates,
        bool allowMeal,
        bool allowComposition,
        bool protectSourceTypewriter)
    {
        AllowTemplates = allowTemplates;
        AllowMeal = allowMeal;
        AllowComposition = allowComposition;
        ProtectSourceTypewriter = protectSourceTypewriter;
    }

    public bool AllowTemplates { get; }

    public bool AllowMeal { get; }

    public bool AllowComposition { get; }

    public bool ProtectSourceTypewriter { get; }

    public bool AllowsFuzzyMatching =>
        AllowTemplates || AllowMeal || AllowComposition;

    public static MatchPolicy SetText =>
        new MatchPolicy(false, false, false, true);

    public static MatchPolicy Full =>
        new MatchPolicy(true, true, true, false);
}

internal readonly struct MatchOutcome
{
    public MatchOutcome(string output, MatchRule rule, string entryId)
    {
        Output = output;
        Rule = rule;
        EntryId = entryId;
    }

    public string Output { get; }

    public MatchRule Rule { get; }

    public string EntryId { get; }
}
