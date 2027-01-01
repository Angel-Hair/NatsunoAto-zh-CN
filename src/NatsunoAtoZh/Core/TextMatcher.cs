using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace NatsunoAtoZh;

/// <summary>
/// Pure matching rules over the immutable catalogue. Generated outputs are
/// never written back into the catalogue; the runtime output registry is only
/// consulted to keep matching idempotent.
/// </summary>
internal sealed class TextMatcher
{
    private const int MaxDepth = 3;
    private const int MaxCompositionLength = 1024;
    private const int MaxCompositionCache = 2048;
    private const string MealVerb = "を食べた。";
    private const string MealTranslationPrefix = "吃了";

    private static readonly Regex Placeholder = new Regex(
        @"\{[0-9][^{}]*\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly TranslationCatalog _catalog;
    private readonly RuntimeOutputRegistry _runtimeOutputs;
    private readonly Dictionary<string, string> _compositionCache =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly object _compositionCacheGate = new object();

    public TextMatcher(TranslationCatalog catalog, RuntimeOutputRegistry runtimeOutputs)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _runtimeOutputs = runtimeOutputs ?? throw new ArgumentNullException(nameof(runtimeOutputs));
    }

    public bool IsKnownOutput(string value)
    {
        return _catalog.IsKnownOutput(value) ||
               (_runtimeOutputs != null && _runtimeOutputs.Contains(value));
    }

    public bool TryTranslate(string input, MatchPolicy policy, out MatchOutcome outcome)
    {
        if (TryTranslateCore(
                input, policy, 0,
                out var result, out var rule, out var entryId))
        {
            outcome = new MatchOutcome(result, rule, entryId);
            return true;
        }

        outcome = default;
        return false;
    }

    private bool TryTranslateCore(
        string input,
        MatchPolicy policy,
        int depth,
        out string result,
        out MatchRule rule,
        out string entryId)
    {
        result = null;
        rule = MatchRule.None;
        entryId = null;
        if (string.IsNullOrEmpty(input) ||
            depth > MaxDepth ||
            TextFilters.IsIgnoredText(input))
        {
            return false;
        }

        // Resolve may run again after Unity re-parses or rebuilds an already
        // translated component. Never feed one of our own outputs back through
        // the source lookup/composition tables; some translations contain
        // source keys as substrings, which otherwise grows them on every pass.
        if (IsKnownOutput(input))
        {
            return false;
        }

        var variants = TextNormalizer.LookupVariants(input);
        foreach (var candidate in variants)
        {
            if (_catalog.TryLookupExact(
                    candidate,
                    policy.ProtectSourceTypewriter,
                    out result,
                    out rule,
                    out entryId))
            {
                return true;
            }
        }

        if (!policy.AllowsFuzzyMatching)
        {
            return false;
        }

        foreach (var candidate in variants)
        {
            if (policy.AllowTemplates &&
                TryTemplate(candidate, policy, depth, out result, out entryId))
            {
                rule = MatchRule.Template;
                return true;
            }

            if (policy.AllowMeal &&
                TryMealMessage(candidate, policy, depth, out result))
            {
                rule = MatchRule.Meal;
                entryId = null;
                return true;
            }

            if (policy.AllowComposition &&
                TryCompose(candidate, policy, depth, out result))
            {
                rule = MatchRule.Composition;
                entryId = null;
                return true;
            }
        }

        result = null;
        rule = MatchRule.None;
        entryId = null;
        return false;
    }

    private bool TryTemplate(
        string input,
        MatchPolicy policy,
        int depth,
        out string result,
        out string entryId)
    {
        result = null;
        entryId = null;
        foreach (var template in _catalog.Templates)
        {
            var match = template.Pattern.Match(input);
            if (!match.Success)
            {
                continue;
            }

            entryId = template.EntryId;
            return TryRenderTemplate(template, match, policy, depth, out result);
        }

        return false;
    }

    private bool TryRenderTemplate(
        TranslationCatalog.TemplateRule template,
        Match match,
        MatchPolicy policy,
        int depth,
        out string result)
    {
        var group = 1;
        result = Placeholder.Replace(template.Translation, placeholder =>
        {
            if (group >= match.Groups.Count)
            {
                return placeholder.Value;
            }

            var value = match.Groups[group++].Value;
            if (depth < MaxDepth &&
                TextFilters.LooksJapanese(value) &&
                TryTranslateCore(
                    value, policy, depth + 1,
                    out var translated, out _, out _))
            {
                return translated;
            }

            return value;
        });
        return true;
    }

    private bool TryMealMessage(
        string input,
        MatchPolicy policy,
        int depth,
        out string result)
    {
        result = null;
        var index = input.IndexOf(MealVerb, StringComparison.Ordinal);
        if (index <= 0 || index + MealVerb.Length >= input.Length)
        {
            return false;
        }

        var dish = input.Substring(0, index);
        var evaluation = input.Substring(index + MealVerb.Length);
        if (!TryTranslateCore(dish, policy, depth + 1, out var dishText, out _, out _) ||
            !TryTranslateCore(
                evaluation, policy, depth + 1, out var evaluationText, out _, out _))
        {
            return false;
        }

        result = MealTranslationPrefix + dishText + "。" + evaluationText;
        return true;
    }

    private bool TryCompose(
        string input,
        MatchPolicy policy,
        int depth,
        out string result)
    {
        result = null;
        if (input.Length > MaxCompositionLength)
        {
            return false;
        }

        lock (_compositionCacheGate)
        {
            if (_compositionCache.TryGetValue(input, out var cached))
            {
                result = cached;
                return cached != null;
            }
        }

        var composed = TryComposeCore(input, policy, depth);
        lock (_compositionCacheGate)
        {
            if (_compositionCache.Count >= MaxCompositionCache)
            {
                _compositionCache.Clear();
            }

            _compositionCache[input] = composed;
        }

        result = composed;
        return composed != null;
    }

    private string TryComposeCore(string input, MatchPolicy policy, int depth)
    {
        var output = new StringBuilder(input.Length);
        var position = 0;
        var matched = 0;
        var longMatched = 0;
        while (position < input.Length)
        {
            if (_catalog.TryGetCompositionEntries(input[position], out var entries))
            {
                var found = false;
                foreach (var entry in entries)
                {
                    var key = entry.Source;
                    if (position + key.Length > input.Length)
                    {
                        continue;
                    }

                    if (!input.AsSpan(position, key.Length).SequenceEqual(key.AsSpan()))
                    {
                        continue;
                    }

                    if (key.Length <= 2 && !HasBoundary(input, position, key.Length))
                    {
                        continue;
                    }

                    output.Append(entry.Translation);
                    matched++;
                    if (key.Length >= 3)
                    {
                        longMatched++;
                    }

                    position += key.Length;
                    found = true;
                    break;
                }

                if (found)
                {
                    continue;
                }
            }

            if (char.IsDigit(input[position]) && _catalog.PrefixTemplates.Count > 0)
            {
                var remainder = input.Substring(position);
                TranslationCatalog.TemplateRule bestRule = null;
                Match bestMatch = null;
                foreach (var template in _catalog.PrefixTemplates)
                {
                    var match = template.PrefixPattern.Match(remainder);
                    if (!match.Success || match.Length == 0)
                    {
                        continue;
                    }

                    if (bestMatch == null ||
                        match.Length > bestMatch.Length ||
                        (match.Length == bestMatch.Length &&
                         template.LiteralChars > bestRule.LiteralChars))
                    {
                        bestMatch = match;
                        bestRule = template;
                    }
                }

                if (bestMatch != null &&
                    TryRenderTemplate(bestRule, bestMatch, policy, depth, out var templateText))
                {
                    output.Append(templateText);
                    matched++;
                    if (bestMatch.Length >= 3)
                    {
                        longMatched++;
                    }

                    position += bestMatch.Length;
                    continue;
                }
            }

            var tagLength = TagLength(input, position);
            if (tagLength > 0)
            {
                output.Append(input, position, tagLength);
                position += tagLength;
                continue;
            }

            if (!TextScript.IsJapaneseLetter(input[position]))
            {
                output.Append(input[position]);
                position++;
                continue;
            }

            return null;
        }

        if (matched == 0 || (longMatched == 0 && matched < 2))
        {
            return null;
        }

        return output.ToString();
    }

    private static bool HasBoundary(string input, int start, int length)
    {
        var beforeJapanese = start > 0 &&
                             TextScript.IsJapaneseLetter(input[start - 1]);
        var afterJapanese = start + length < input.Length &&
                            TextScript.IsJapaneseLetter(input[start + length]);
        return !beforeJapanese && !afterJapanese;
    }

    private static int TagLength(string input, int start)
    {
        if (input[start] != '<')
        {
            return 0;
        }

        var end = input.IndexOf('>', start + 1);
        if (end <= start + 1)
        {
            return 0;
        }

        for (var i = start + 1; i < end; i++)
        {
            if (input[i] == '<')
            {
                return 0;
            }
        }

        return end - start + 1;
    }
}
