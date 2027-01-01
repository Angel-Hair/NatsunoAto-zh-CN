using System;

namespace NatsunoAtoZh;

/// <summary>
/// Combines matching, known-output protection and component-scoped typewriter
/// prefixes into one explicit decision. No consumer should infer font or dump
/// behaviour from a single "Chinese" boolean again.
/// </summary>
internal sealed class TextResolver
{
    private static readonly string[] DisplayPrefixes = { "TIPS: ", "TIPS:" };

    private readonly TranslationCatalog _catalog;
    private readonly TextMatcher _matcher;
    private readonly RuntimeOutputRegistry _runtimeOutputs;

    public TextResolver(
        TranslationCatalog catalog,
        TextMatcher matcher,
        RuntimeOutputRegistry runtimeOutputs)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _matcher = matcher ?? throw new ArgumentNullException(nameof(matcher));
        _runtimeOutputs = runtimeOutputs ?? throw new ArgumentNullException(nameof(runtimeOutputs));
    }

    public TextResolution Resolve(
        string input,
        MatchPolicy policy,
        string componentLastOutput = null)
    {
        if (string.IsNullOrEmpty(input))
        {
            return new TextResolution(input, input, ResolutionKind.Untranslated);
        }

        if (TextFilters.IsIgnoredText(input))
        {
            return new TextResolution(input, input, ResolutionKind.Ignored);
        }

        if (IsKnownOutput(input) ||
            (!string.IsNullOrEmpty(componentLastOutput) &&
             string.Equals(input, componentLastOutput, StringComparison.Ordinal)))
        {
            return new TextResolution(input, input, ResolutionKind.KnownOutput);
        }

        if (_matcher.TryTranslate(input, policy, out var outcome))
        {
            return new TextResolution(
                input,
                outcome.Output,
                ResolutionKind.Translated,
                outcome.Rule,
                outcome.EntryId);
        }

        foreach (var prefix in DisplayPrefixes)
        {
            if (input.Length <= prefix.Length ||
                !input.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var payload = input.Substring(prefix.Length);
            if (IsKnownOutput(payload))
            {
                return new TextResolution(input, input, ResolutionKind.KnownOutput);
            }

            if (_matcher.TryTranslate(payload, policy, out var payloadOutcome))
            {
                return new TextResolution(
                    input,
                    prefix + payloadOutcome.Output,
                    ResolutionKind.Translated,
                    MatchRule.Tips,
                    payloadOutcome.EntryId);
            }
        }

        // Typewriters may expose a growing prefix of the final translated
        // string. Keep the Chinese font while that prefix is on screen, but
        // only for the component we last produced that translation for.
        if (!string.IsNullOrEmpty(componentLastOutput) &&
            input.Length < componentLastOutput.Length &&
            componentLastOutput.StartsWith(input, StringComparison.Ordinal))
        {
            return new TextResolution(input, input, ResolutionKind.PartialOutput);
        }

        return new TextResolution(input, input, ResolutionKind.Untranslated);
    }

    private bool IsKnownOutput(string value)
    {
        return _catalog.IsKnownOutput(value) || _runtimeOutputs.Contains(value);
    }
}
