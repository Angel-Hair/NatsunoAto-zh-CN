using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NatsunoAtoZh;

/// <summary>
/// Immutable translation catalogue loaded once at startup. Runtime-generated
/// outputs never modify this object.
/// </summary>
internal sealed class TranslationCatalog
{
    internal sealed class TemplateRule
    {
        public Regex Pattern;
        public Regex PrefixPattern;
        public string Translation;
        public int LiteralChars;
        public string Source;
        public string EntryId;
    }

    internal sealed class CompositionEntry
    {
        public string Source;
        public string Translation;
        public string EntryId;
    }

    private const string SourceEmphasisOpen = "<em>";
    private const string SourceEmphasisClose = "</em>";
    private const string RuntimeEmphasisOpen = "<color=#FFB3D4>";
    private const string RuntimeEmphasisClose = "</color>";

    private static readonly Regex Placeholder = new Regex(
        @"\{[0-9][^{}]*\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex AnyCjk = new Regex(
        @"[\u3040-\u30ff\u3400-\u4dbf\u4e00-\u9fff]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly Dictionary<string, string> _exact =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _aliases =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _entryIds =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _aliasEntryIds =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly HashSet<string> _knownOutputs =
        new HashSet<string>(StringComparer.Ordinal);
    private readonly List<TemplateRule> _templates = new List<TemplateRule>();
    private readonly List<TemplateRule> _prefixTemplates = new List<TemplateRule>();
    private readonly Dictionary<char, List<CompositionEntry>> _compositionKeys =
        new Dictionary<char, List<CompositionEntry>>();
    private readonly HashSet<string> _sourcePrefixOfLonger =
        new HashSet<string>(StringComparer.Ordinal);

    private TranslationCatalog()
    {
    }

    public int Count => _exact.Count;

    public IEnumerable<KeyValuePair<string, string>> Entries => _exact;

    public IEnumerable<string> KnownOutputs => _knownOutputs;

    internal IReadOnlyList<TemplateRule> Templates => _templates;

    internal IReadOnlyList<TemplateRule> PrefixTemplates => _prefixTemplates;

    public static TranslationCatalog Load(string directory, Action<string> warn = null)
    {
        var catalog = new TranslationCatalog();
        if (!Directory.Exists(directory))
        {
            catalog.BuildDerived();
            return catalog;
        }

        foreach (var path in Directory.GetFiles(directory, "*.jsonl", SearchOption.AllDirectories)
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var lineNo = 0;
            foreach (var line in File.ReadLines(path))
            {
                lineNo++;
                if (string.IsNullOrWhiteSpace(line) ||
                    line.TrimStart().StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    var original = root.TryGetProperty("original", out var o) ? o.GetString() : null;
                    var text = root.TryGetProperty("text", out var t) ? t.GetString() : null;
                    var id = root.TryGetProperty("id", out var i) ? i.GetString() : null;
                    if (string.IsNullOrEmpty(original) || text == null)
                    {
                        continue;
                    }

                    catalog.AddEntry(original, text, id, warn);
                }
                catch (Exception e)
                {
                    warn?.Invoke("Bad translation line " + path + ":" + lineNo + ": " + e.Message);
                }
            }
        }

        catalog.BuildDerived();
        return catalog;
    }

    public static TranslationCatalog FromEntries(
        IEnumerable<KeyValuePair<string, string>> entries,
        Action<string> warn = null)
    {
        var catalog = new TranslationCatalog();
        if (entries != null)
        {
            foreach (var pair in entries)
            {
                if (pair.Key == null || pair.Value == null)
                {
                    continue;
                }

                catalog.AddEntry(pair.Key, pair.Value, null, warn);
            }
        }

        catalog.BuildDerived();
        return catalog;
    }

    private void AddEntry(string original, string text, string id, Action<string> warn)
    {
        if (_exact.TryGetValue(original, out var old) && old != text)
        {
            warn?.Invoke("Duplicate translation for source '" + Preview(original) +
                         "'; using the later entry.");
        }

        _exact[original] = text;
        if (!string.IsNullOrEmpty(id))
        {
            _entryIds[original] = id;
        }
    }

    private void BuildDerived()
    {
        _knownOutputs.Clear();
        _aliases.Clear();
        _aliasEntryIds.Clear();
        _templates.Clear();
        _prefixTemplates.Clear();
        _compositionKeys.Clear();
        _sourcePrefixOfLonger.Clear();

        foreach (var pair in _exact)
        {
            _knownOutputs.Add(pair.Value);
        }

        // The game rewrites <em> emphasis markup into a color tag before TMP
        // sees the text. Register the runtime form as a lookup alias.
        foreach (var pair in _exact)
        {
            var runtimeKey = ToRuntimeEmphasis(pair.Key);
            if (runtimeKey == pair.Key ||
                _exact.ContainsKey(runtimeKey) ||
                _aliases.ContainsKey(runtimeKey))
            {
                continue;
            }

            var runtimeValue = ToRuntimeEmphasis(pair.Value);
            _aliases[runtimeKey] = runtimeValue;
            _knownOutputs.Add(runtimeValue);
            if (_entryIds.TryGetValue(pair.Key, out var id))
            {
                _aliasEntryIds[runtimeKey] = id;
            }
        }

        foreach (var pair in _exact)
        {
            BuildTemplateRules(pair.Key, pair.Value, GetEntryId(pair.Key));
        }

        _templates.Sort((a, b) => b.LiteralChars.CompareTo(a.LiteralChars));
        _prefixTemplates.Sort((a, b) => b.LiteralChars.CompareTo(a.LiteralChars));

        var seenCompositionKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in _exact)
        {
            AddCompositionKey(pair.Key, pair.Value, GetEntryId(pair.Key), seenCompositionKeys);
        }

        foreach (var pair in _aliases)
        {
            var id = _aliasEntryIds.TryGetValue(pair.Key, out var value) ? value : null;
            AddCompositionKey(pair.Key, pair.Value, id, seenCompositionKeys);
        }

        foreach (var list in _compositionKeys.Values)
        {
            list.Sort((a, b) => b.Source.Length.CompareTo(a.Source.Length));
        }

        // Some typewriters send a source string one character at a time. Never
        // translate a short source or a source that is a strict prefix of a
        // longer source from the TMP SetText hook.
        var keys = _exact.Keys.Concat(_aliases.Keys)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(k => k.Length)
            .ThenBy(k => k, StringComparer.Ordinal)
            .ToArray();
        for (var i = 0; i < keys.Length; i++)
        {
            var key = keys[i];
            for (var j = i + 1; j < keys.Length; j++)
            {
                if (keys[j].Length > key.Length &&
                    keys[j].StartsWith(key, StringComparison.Ordinal))
                {
                    _sourcePrefixOfLonger.Add(key);
                    break;
                }
            }
        }
    }

    public bool IsKnownOutput(string value)
    {
        return !string.IsNullOrEmpty(value) && _knownOutputs.Contains(value);
    }

    public bool TryLookupExact(
        string value,
        bool protectTypewriterSource,
        out string result,
        out MatchRule rule,
        out string entryId)
    {
        result = null;
        rule = MatchRule.None;
        entryId = null;
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        if (protectTypewriterSource &&
            (value.Length <= 2 || _sourcePrefixOfLonger.Contains(value)))
        {
            return false;
        }

        if (_exact.TryGetValue(value, out var exact))
        {
            result = exact;
            rule = MatchRule.Exact;
            _entryIds.TryGetValue(value, out entryId);
            return true;
        }

        if (_aliases.TryGetValue(value, out var alias))
        {
            result = alias;
            rule = MatchRule.Alias;
            _aliasEntryIds.TryGetValue(value, out entryId);
            return true;
        }

        return false;
    }

    internal bool TryGetCompositionEntries(char first, out List<CompositionEntry> entries)
    {
        return _compositionKeys.TryGetValue(first, out entries);
    }

    public string CollectTranslationCharacters()
    {
        var characters = new HashSet<char>();
        foreach (var value in _knownOutputs)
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

    private string GetEntryId(string source)
    {
        return _entryIds.TryGetValue(source, out var id) ? id : null;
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

    private void BuildTemplateRules(string key, string translation, string entryId)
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

        var options = RegexOptions.Singleline |
                      RegexOptions.CultureInvariant |
                      RegexOptions.Compiled;
        var rule = new TemplateRule
        {
            Pattern = new Regex("^" + body + "$", options),
            Translation = translation,
            LiteralChars = literalChars,
            Source = key,
            EntryId = entryId,
        };
        _templates.Add(rule);

        var startsWithPlaceholder = matches.Count > 0 && matches[0].Index == 0;
        if (startsWithPlaceholder && literalChars > 0)
        {
            rule.PrefixPattern = new Regex("^" + body, options);
            _prefixTemplates.Add(rule);
        }
    }

    private void AddCompositionKey(
        string key,
        string value,
        string entryId,
        HashSet<string> seen)
    {
        if (string.IsNullOrEmpty(key) || !seen.Add(key))
        {
            return;
        }

        if (Placeholder.IsMatch(key) || !AnyCjk.IsMatch(key))
        {
            return;
        }

        if (!_compositionKeys.TryGetValue(key[0], out var list))
        {
            list = new List<CompositionEntry>();
            _compositionKeys[key[0]] = list;
        }

        list.Add(new CompositionEntry
        {
            Source = key,
            Translation = value,
            EntryId = entryId,
        });
    }

    private static string Preview(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        return value.Length <= 30 ? value : value.Substring(0, 30) + "...";
    }
}
