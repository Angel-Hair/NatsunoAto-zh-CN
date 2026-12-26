using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BepInEx.Logging;

namespace NatsunoAtoZh;

internal enum MatchMode
{
    Setter,
    Sweep,
    Dialogue,
}

internal sealed class TemplateRule
{
    public Regex Pattern;
    public Regex PrefixPattern;
    public string Translation;
    public int LiteralChars;
}

internal static class TranslationStore
{
    private const int MaxDepth = 3;
    private const int MaxCompositionLength = 1024;
    private const int MaxCompositionCache = 2048;
    private const string SourceEmphasisOpen = "<em>";
    private const string SourceEmphasisClose = "</em>";
    private const string RuntimeEmphasisOpen = "<color=#FFB3D4>";
    private const string RuntimeEmphasisClose = "</color>";
    private const string MealVerb = "を食べた。";
    private const string MealTranslationPrefix = "吃了";

    private static readonly Dictionary<string, string> Exact =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Aliases =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private static readonly HashSet<string> TranslationValues =
        new HashSet<string>(StringComparer.Ordinal);
    private static readonly HashSet<string> TranslationPrefixes =
        new HashSet<string>(StringComparer.Ordinal);
    private static readonly List<TemplateRule> Templates = new List<TemplateRule>();
    private static readonly List<TemplateRule> PrefixTemplates = new List<TemplateRule>();
    private static readonly Dictionary<char, List<KeyValuePair<string, string>>> CompositionKeys =
        new Dictionary<char, List<KeyValuePair<string, string>>>();
    private static readonly HashSet<string> PrefixOfLonger = new HashSet<string>(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> CompositionCache =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private static readonly object CompositionCacheGate = new object();

    private static readonly Regex Placeholder =
        new Regex(@"\{[0-9][^{}]*\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex AnyCjk =
        new Regex(@"[\u3040-\u30ff\u3400-\u4dbf\u4e00-\u9fff]", RegexOptions.Compiled);
    private static readonly Regex TechnicalStats =
        new Regex(@"^\s*\d+(?:\.\d+)?\s*%\s*\|\s*痛みしきい値:",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static ManualLogSource _log;

    public static int Count => Exact.Count;

    /// <summary>
    /// Every non-control character used by the translated output. The bundled
    /// font is selected only when it can render this complete character set.
    /// </summary>
    public static string CollectTranslationCharacters()
    {
        var characters = new HashSet<char>();
        foreach (var value in TranslationValues)
        {
            if (string.IsNullOrEmpty(value))
            {
                continue;
            }

            foreach (var character in value)
            {
                if (char.IsControl(character))
                {
                    continue;
                }

                characters.Add(character);
            }
        }

        var result = new char[characters.Count];
        characters.CopyTo(result);
        Array.Sort(result);
        return new string(result);
    }

    public static int Load(string directory, ManualLogSource logger)
    {
        _log = logger;
        Exact.Clear();
        Aliases.Clear();
        TranslationValues.Clear();
        TranslationPrefixes.Clear();
        Templates.Clear();
        PrefixTemplates.Clear();
        CompositionKeys.Clear();
        PrefixOfLonger.Clear();
        lock (CompositionCacheGate)
        {
            CompositionCache.Clear();
        }

        if (!Directory.Exists(directory))
        {
            return 0;
        }

        foreach (var path in Directory.GetFiles(directory, "*.jsonl", SearchOption.AllDirectories)
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var lineNo = 0;
            foreach (var line in File.ReadLines(path))
            {
                lineNo++;
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    var original = root.TryGetProperty("original", out var o) ? o.GetString() : null;
                    var text = root.TryGetProperty("text", out var t) ? t.GetString() : null;
                    if (string.IsNullOrEmpty(original) || text == null)
                    {
                        continue;
                    }

                    if (Exact.TryGetValue(original, out var old) && old != text)
                    {
                        logger?.LogWarning("Duplicate translation for source '" +
                            Preview(original) + "'; using the later entry.");
                    }

                    Exact[original] = text;
                }
                catch (Exception e)
                {
                    logger?.LogWarning("Bad translation line " + path + ":" + lineNo + ": " + e.Message);
                }
            }
        }

        BuildDerivedTables();
        return Exact.Count;
    }

    private static string Preview(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        return value.Length <= 30 ? value : value.Substring(0, 30) + "...";
    }

    private static void BuildDerivedTables()
    {
        TranslationPrefixes.Clear();
        Templates.Clear();
        PrefixTemplates.Clear();
        CompositionKeys.Clear();
        PrefixOfLonger.Clear();

        foreach (var pair in Exact)
        {
            RememberTranslationValue(pair.Value);
        }

        // The game rewrites <em> emphasis markup into a color tag before TMP
        // sees the text. Register the runtime form as a lookup alias with a
        // matching runtime tag in the translated value.
        foreach (var pair in Exact)
        {
            var runtimeKey = ToRuntimeEmphasis(pair.Key);
            if (runtimeKey == pair.Key ||
                Exact.ContainsKey(runtimeKey) ||
                Aliases.ContainsKey(runtimeKey))
            {
                continue;
            }

            var runtimeValue = ToRuntimeEmphasis(pair.Value);
            Aliases[runtimeKey] = runtimeValue;
            RememberTranslationValue(runtimeValue);
        }

        foreach (var pair in Exact)
        {
            BuildTemplateRules(pair.Key, pair.Value);
        }

        Templates.Sort((a, b) => b.LiteralChars.CompareTo(a.LiteralChars));
        PrefixTemplates.Sort((a, b) => b.LiteralChars.CompareTo(a.LiteralChars));

        var seenCompositionKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in Exact)
        {
            AddCompositionKey(pair.Key, pair.Value, seenCompositionKeys);
        }

        foreach (var pair in Aliases)
        {
            AddCompositionKey(pair.Key, pair.Value, seenCompositionKeys);
        }

        foreach (var list in CompositionKeys.Values)
        {
            list.Sort((a, b) => b.Key.Length.CompareTo(a.Key.Length));
        }

        // Full sentences can share a prefix. The TMP setter is called per
        // character by some typewriters, so never translate a source string
        // that is also a strict prefix of a longer source from that hook.
        var keys = Exact.Keys.Concat(Aliases.Keys)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(k => k.Length)
            .ThenBy(k => k, StringComparer.Ordinal)
            .ToArray();
        for (var i = 0; i < keys.Length; i++)
        {
            var key = keys[i];
            for (var j = i + 1; j < keys.Length; j++)
            {
                if (keys[j].Length > key.Length && keys[j].StartsWith(key, StringComparison.Ordinal))
                {
                    PrefixOfLonger.Add(key);
                    break;
                }
            }
        }
    }

    private static string ToRuntimeEmphasis(string value)
    {
        if (string.IsNullOrEmpty(value) ||
            value.IndexOf(SourceEmphasisOpen, StringComparison.Ordinal) < 0)
        {
            return value;
        }

        return value
            .Replace(SourceEmphasisOpen, RuntimeEmphasisOpen)
            .Replace(SourceEmphasisClose, RuntimeEmphasisClose);
    }

    private static void BuildTemplateRules(string key, string translation)
    {
        if (!Placeholder.IsMatch(key))
        {
            return;
        }

        var matches = Placeholder.Matches(key);
        var literalChars = 0;
        var last = 0;
        var body = new StringBuilder();
        foreach (Match match in matches)
        {
            var literal = key.Substring(last, match.Index - last);
            literalChars += literal.Length;
            body.Append(Regex.Escape(literal));
            body.Append("(.+?)");
            last = match.Index + match.Length;
        }

        var tail = key.Substring(last);
        literalChars += tail.Length;
        body.Append(Regex.Escape(tail));

        var options = RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.Compiled;
        var rule = new TemplateRule
        {
            Pattern = new Regex("^" + body + "$", options),
            Translation = translation,
            LiteralChars = literalChars,
        };
        Templates.Add(rule);

        var startsWithPlaceholder = matches.Count > 0 && matches[0].Index == 0;
        if (startsWithPlaceholder && literalChars > 0)
        {
            rule.PrefixPattern = new Regex("^" + body, options);
            PrefixTemplates.Add(rule);
        }
    }

    private static void AddCompositionKey(
        string key, string value, HashSet<string> seen)
    {
        if (string.IsNullOrEmpty(key) || !seen.Add(key))
        {
            return;
        }

        if (Placeholder.IsMatch(key) || !LooksJapanese(key))
        {
            return;
        }

        if (!CompositionKeys.TryGetValue(key[0], out var list))
        {
            list = new List<KeyValuePair<string, string>>();
            CompositionKeys[key[0]] = list;
        }

        list.Add(new KeyValuePair<string, string>(key, value));
    }

    private static bool TryLookupExact(string input, out string result)
    {
        result = null;
        if (string.IsNullOrEmpty(input))
        {
            return false;
        }

        if (Exact.TryGetValue(input, out var text) || Aliases.TryGetValue(input, out text))
        {
            result = text;
            return true;
        }

        return false;
    }

    private static bool TryExact(string input, MatchMode mode, out string result)
    {
        result = null;
        if (mode == MatchMode.Setter)
        {
            if (input.Length <= 2 || PrefixOfLonger.Contains(input))
            {
                return false;
            }
        }

        return TryLookupExact(input, out result);
    }

    private static bool TryRenderTemplate(
        TemplateRule rule, Match match, MatchMode mode, int depth, out string result)
    {
        var group = 1;
        result = Placeholder.Replace(rule.Translation, m =>
        {
            if (group >= match.Groups.Count)
            {
                return m.Value;
            }

            var value = match.Groups[group++].Value;
            if (depth < MaxDepth &&
                LooksJapanese(value) &&
                TryTranslateCore(value, mode, depth + 1, out var translated))
            {
                return translated;
            }

            return value;
        });
        return true;
    }

    private static bool TryTemplate(
        string input, MatchMode mode, int depth, out string result)
    {
        result = null;
        foreach (var rule in Templates)
        {
            var match = rule.Pattern.Match(input);
            if (match.Success)
            {
                return TryRenderTemplate(rule, match, mode, depth, out result);
            }
        }

        return false;
    }

    private static bool TryMealMessage(
        string input, MatchMode mode, int depth, out string result)
    {
        result = null;
        var index = input.IndexOf(MealVerb, StringComparison.Ordinal);
        if (index <= 0 || index + MealVerb.Length >= input.Length)
        {
            return false;
        }

        var dish = input.Substring(0, index);
        var evaluation = input.Substring(index + MealVerb.Length);
        if (!TryTranslateCore(dish, mode, depth + 1, out var dishText) ||
            !TryTranslateCore(evaluation, mode, depth + 1, out var evaluationText))
        {
            return false;
        }

        result = MealTranslationPrefix + dishText + "。" + evaluationText;
        return true;
    }

    private static bool TryCompose(
        string input, MatchMode mode, int depth, out string result)
    {
        result = null;
        if (input.Length > MaxCompositionLength)
        {
            return false;
        }

        lock (CompositionCacheGate)
        {
            if (CompositionCache.TryGetValue(input, out var cached))
            {
                result = cached;
                return cached != null;
            }
        }

        var composed = TryComposeCore(input, mode, depth);
        lock (CompositionCacheGate)
        {
            if (CompositionCache.Count >= MaxCompositionCache)
            {
                CompositionCache.Clear();
            }

            CompositionCache[input] = composed;
        }

        result = composed;
        return composed != null;
    }

    private static string TryComposeCore(string input, MatchMode mode, int depth)
    {
        var output = new StringBuilder(input.Length);
        var position = 0;
        var matched = 0;
        var longMatched = 0;
        while (position < input.Length)
        {
            if (CompositionKeys.TryGetValue(input[position], out var entries))
            {
                var found = false;
                foreach (var entry in entries)
                {
                    var key = entry.Key;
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

                    output.Append(entry.Value);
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

            if (char.IsDigit(input[position]) && PrefixTemplates.Count > 0)
            {
                var remainder = input.Substring(position);
                TemplateRule bestRule = null;
                Match bestMatch = null;
                foreach (var rule in PrefixTemplates)
                {
                    var match = rule.PrefixPattern.Match(remainder);
                    if (!match.Success || match.Length == 0)
                    {
                        continue;
                    }

                    if (bestMatch == null ||
                        match.Length > bestMatch.Length ||
                        (match.Length == bestMatch.Length &&
                         rule.LiteralChars > bestRule.LiteralChars))
                    {
                        bestMatch = match;
                        bestRule = rule;
                    }
                }

                if (bestMatch != null &&
                    TryRenderTemplate(bestRule, bestMatch, mode, depth, out var templateText))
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

            if (!IsJapaneseLetter(input[position]))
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
        var beforeJapanese = start > 0 && IsJapaneseLetter(input[start - 1]);
        var afterJapanese = start + length < input.Length &&
                            IsJapaneseLetter(input[start + length]);
        return !beforeJapanese && !afterJapanese;
    }

    private static bool IsJapaneseLetter(char character)
    {
        return (character >= '\u3040' && character <= '\u30ff') ||
               (character >= '\u3400' && character <= '\u4dbf') ||
               (character >= '\u4e00' && character <= '\u9fff') ||
               (character >= '\uf900' && character <= '\ufaff') ||
               (character >= '\uff66' && character <= '\uff9f');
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

    private static string StripInvisible(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        StringBuilder builder = null;
        for (var i = 0; i < value.Length; i++)
        {
            var character = value[i];
            if (!IsInvisibleForLookup(character))
            {
                builder?.Append(character);
                continue;
            }

            if (builder == null)
            {
                builder = new StringBuilder(value.Length);
                builder.Append(value, 0, i);
            }
        }

        return builder?.ToString() ?? value;
    }

    private static bool IsInvisibleForLookup(char character)
    {
        return character == '\u200B' ||
               character == '\u200C' ||
               character == '\u200D' ||
               character == '\u2060' ||
               character == '\uFEFF' ||
               character == '\u00AD';
    }

    private static List<string> LookupVariants(string input)
    {
        var variants = new List<string>(4);
        AddVariant(variants, input);
        if (input.IndexOf('\r') >= 0)
        {
            var lf = input.Replace("\r\n", "\n").Replace('\r', '\n');
            AddVariant(variants, lf);
        }

        AddVariant(variants, input.Trim());

        var stripped = StripInvisible(input);
        if (!ReferenceEquals(stripped, input))
        {
            AddVariant(variants, stripped);
            if (stripped.IndexOf('\r') >= 0)
            {
                AddVariant(variants, stripped.Replace("\r\n", "\n").Replace('\r', '\n'));
            }

            AddVariant(variants, stripped.Trim());
        }

        return variants;
    }

    private static void AddVariant(List<string> variants, string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        for (var i = 0; i < variants.Count; i++)
        {
            if (string.Equals(variants[i], value, StringComparison.Ordinal))
            {
                return;
            }
        }

        variants.Add(value);
    }

    private static bool TryTranslateCore(
        string input, MatchMode mode, int depth, out string result)
    {
        result = null;
        if (string.IsNullOrEmpty(input) || depth > MaxDepth || IsIgnoredText(input))
        {
            return false;
        }

        var variants = LookupVariants(input);
        foreach (var candidate in variants)
        {
            if (TryExact(candidate, mode, out result))
            {
                return true;
            }
        }

        if (mode == MatchMode.Setter)
        {
            return false;
        }

        foreach (var candidate in variants)
        {
            if (TryTemplate(candidate, mode, depth, out result) ||
                TryMealMessage(candidate, mode, depth, out result) ||
                TryCompose(candidate, mode, depth, out result))
            {
                if (!string.IsNullOrEmpty(result))
                {
                    RememberTranslationValue(result);
                }

                return true;
            }
        }

        result = null;
        return false;
    }

    public static bool TryTranslate(string input, MatchMode mode, out string result)
    {
        return TryTranslateCore(input, mode, 0, out result);
    }

    public static bool LooksJapanese(string value)
    {
        return !string.IsNullOrEmpty(value) && AnyCjk.IsMatch(value);
    }

    public static bool IsIgnoredText(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        if (TechnicalStats.IsMatch(value))
        {
            return true;
        }

        if (value.Contains("痛みしきい値:", StringComparison.Ordinal) &&
            value.Contains("快感計算量:", StringComparison.Ordinal) &&
            value.Contains("LVL:", StringComparison.Ordinal))
        {
            return true;
        }

        return value.Contains("<noparse>ver", StringComparison.Ordinal) &&
               value.Contains("</noparse>", StringComparison.Ordinal);
    }

    public static bool IsKnownTranslation(string value)
    {
        return !string.IsNullOrEmpty(value) && TranslationValues.Contains(value);
    }

    public static bool IsKnownTranslationPrefix(string value)
    {
        return !string.IsNullOrEmpty(value) && TranslationPrefixes.Contains(value);
    }

    private static void RememberTranslationValue(string value)
    {
        if (string.IsNullOrEmpty(value) || !TranslationValues.Add(value))
        {
            return;
        }

        for (var length = 1; length <= value.Length; length++)
        {
            TranslationPrefixes.Add(value.Substring(0, length));
        }
    }
}
