using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NatsunoAtoZh;

namespace NatsunoAtoZh.Core.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private sealed class Engine
    {
        public TranslationCatalog Catalog { get; }
        public RuntimeOutputRegistry Runtime { get; }
        public TextMatcher Matcher { get; }
        public TextResolver Resolver { get; }

        public Engine(TranslationCatalog catalog, int registryCapacity = 4096)
        {
            Catalog = catalog;
            Runtime = new RuntimeOutputRegistry(registryCapacity);
            Matcher = new TextMatcher(catalog, Runtime);
            Resolver = new TextResolver(catalog, Matcher, Runtime);
        }

        public TextResolution Full(string input, string lastOutput = null)
        {
            return Resolver.Resolve(input, MatchPolicy.Full, lastOutput);
        }

        public TextResolution SetText(string input, string lastOutput = null)
        {
            return Resolver.Resolve(input, MatchPolicy.SetText, lastOutput);
        }

        public TextResolution RunPipelineStep(string input, string lastOutput = null)
        {
            var resolution = Full(input, lastOutput);
            if (TextPolicies.ShouldRegisterOutput(resolution) &&
                !Catalog.IsKnownOutput(resolution.Output))
            {
                Runtime.Add(resolution.Output);
            }

            return resolution;
        }
    }

    private static int Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);

        Run("numeric strings never request Chinese font", NumericStringsNeverUseChineseFont);
        Run("numeric component prefixes never request Chinese font", NumericComponentPrefixesNeverUseChineseFont);
        Run("Han translations request Chinese font and are not dumped", HanTranslationUsesChineseFont);
        Run("punctuation-only translations keep the game font", PunctuationOnlyTranslationKeepsGameFont);
        Run("known outputs are not translated twice", KnownOutputIsNotTranslatedTwice);
        Run("template {0}件 does not amplify known output", TemplateDoesNotAmplifyKnownOutput);
        Run("template outputs register as exact runtime outputs", TemplateOutputRegistersAsRuntimeOutput);
        Run("component partial output is component-scoped", ComponentPartialOutputIsScoped);
        Run("SetText policy protects short and prefixed sources", SetTextPolicyProtectsSourcePrefixes);
        Run("SetText policy skips fuzzy templates", SetTextPolicySkipsFuzzyTemplates);
        Run("TIPS wrapper keeps prefix and translates payload", TipsWrapperWorks);
        Run("ignored technical strings are skipped", IgnoredTechnicalStringsAreSkipped);
        Run("template captures are translated without re-translating outputs", TemplateCaptureTranslationWorks);
        Run("controlled composition translates known segments", CompositionTranslatesKnownSegments);
        Run("controlled composition rejects uncovered Japanese", CompositionRejectsUncoveredJapanese);
        Run("meal message uses Chinese word order", MealMessageUsesChineseWordOrder);
        Run("runtime emphasis alias remains supported", RuntimeEmphasisAliasWorks);
        Run("vertical font metrics normalize to a common scale", FontMetricsNormalizeToCommonScale);
        Run("vertical font metrics signatures group matching metrics", FontMetricSignaturesGroupMatchingMetrics);
        Run("runtime output registry is bounded LRU", RuntimeOutputRegistryIsBounded);
        Run("font switch policy defers only during graphics rebuild", FontSwitchPolicyDefersOnlyDuringRebuild);
        Run("deferred queue deduplicates and drains", DeferredQueueDeduplicatesAndDrains);
        Run("Han detection includes supplementary ideographs", HanDetectionCoversSupplementaryPlanes);
        Run("identity translations resolve stably", IdentityTranslationsResolveStably);
        Run("component last output is recognized after registry loss", ComponentLastOutputRecognized);
        Run("all committed outputs resolve idempotently", AllCommittedOutputsAreIdempotent);
        Run("committed source/output overlaps are identity only", CommittedOverlapsAreIdentityOnly);

        Console.WriteLine();
        Console.WriteLine(_passed + " passed, " + _failed + " failed");
        return _failed == 0 ? 0 : 1;
    }

    private static void NumericStringsNeverUseChineseFont()
    {
        var engine = BuildEngine(
            ("12件", "12件"),
            ("8月21日", "8月21日"),
            ("1文", "1句"),
            ("{0}円", "{0}日元"),
            ("{0}件", "{0}件"),
            ("進捗", "进度"));

        foreach (var text in new[]
                 {
                     "9", "12", "8", "1", "HP", "/", "+", "%",
                     "1 / 20", "20/20", "--:--",
                 })
        {
            var resolution = engine.Full(text);
            Check(!TextPolicies.NeedsChineseFont(resolution),
                "font requested for " + text + " (" + resolution.Kind + ")");
            Check(resolution.Kind == ResolutionKind.Untranslated,
                text + " classified as " + resolution.Kind);
        }

        for (var value = 0; value <= 100; value++)
        {
            var text = value.ToString();
            var resolution = engine.Full(text);
            Check(!TextPolicies.NeedsChineseFont(resolution),
                "font requested for number " + text);
        }
    }

    private static void NumericComponentPrefixesNeverUseChineseFont()
    {
        var engine = BuildEngine(("12件", "12件"));
        var resolution = engine.Full("12", "12件");
        Check(resolution.Kind == ResolutionKind.PartialOutput,
            "expected PartialOutput, got " + resolution.Kind);
        Check(!TextPolicies.NeedsChineseFont(resolution),
            "numeric partial requested Chinese font");
        Check(!TextPolicies.ShouldDump(resolution),
            "recognized partial should not be dumped");
    }

    private static void HanTranslationUsesChineseFont()
    {
        var engine = BuildEngine(("進捗", "进度"));
        var resolution = engine.Full("進捗");
        Check(resolution.Kind == ResolutionKind.Translated,
            "expected Translated, got " + resolution.Kind);
        Check(resolution.Output == "进度", "unexpected output " + resolution.Output);
        Check(TextPolicies.NeedsChineseFont(resolution),
            "Han output did not request Chinese font");
        Check(!TextPolicies.ShouldDump(resolution),
            "translated output was marked for dump");
    }

    private static void PunctuationOnlyTranslationKeepsGameFont()
    {
        var engine = BuildEngine(("……っ！", "……！"));
        var resolution = engine.Full("……っ！");
        Check(resolution.Kind == ResolutionKind.Translated,
            "expected Translated, got " + resolution.Kind);
        Check(resolution.Output == "……！", "unexpected output " + resolution.Output);
        Check(!TextPolicies.NeedsChineseFont(resolution),
            "punctuation-only output requested Chinese font");
    }

    private static void KnownOutputIsNotTranslatedTwice()
    {
        var engine = BuildEngine(("小物", "小物件"), ("{0}件", "{0}件"));
        var engine2 = BuildEngine(("進捗", "进度"));
        var known = engine2.Full("进度");
        Check(known.Kind == ResolutionKind.KnownOutput,
            "expected KnownOutput, got " + known.Kind);
        Check(known.Output == "进度", "known output changed");

        var direct = engine.Matcher.TryTranslate("小物件", MatchPolicy.Full, out var outcome);
        Check(!direct, "matcher translated an already translated value: " + outcome.Output);
    }

    private static void TemplateDoesNotAmplifyKnownOutput()
    {
        var engine = BuildEngine(("小物", "小物件"), ("{0}件", "{0}件"));
        var first = engine.Full("小物");
        Check(first.Output == "小物件", "first translation was " + first.Output);
        var second = engine.Full("小物件");
        Check(second.Kind == ResolutionKind.KnownOutput,
            "second pass classified as " + second.Kind);
        Check(second.Output == "小物件", "second pass changed to " + second.Output);
        var third = engine.Full("小物件");
        Check(third.Output == "小物件", "third pass changed to " + third.Output);
    }

    private static void TemplateOutputRegistersAsRuntimeOutput()
    {
        var engine = BuildEngine(("{0}円", "{0}日元"));
        var resolution = engine.RunPipelineStep("922円");
        Check(resolution.Kind == ResolutionKind.Translated,
            "expected Translated, got " + resolution.Kind);
        Check(resolution.Output == "922日元", "unexpected template output " + resolution.Output);
        Check(resolution.Rule == MatchRule.Template, "expected Template rule");
        Check(TextPolicies.NeedsChineseFont(resolution),
            "template output with Han did not request Chinese font");
        Check(engine.Runtime.Contains("922日元"), "runtime output was not registered");

        var numeric = engine.Full("922日");
        Check(numeric.Kind == ResolutionKind.Untranslated,
            "numeric-looking prefix was treated as a translation: " + numeric.Kind);
        Check(!PartialRequestsChineseFont(engine, "922", "922日元"),
            "numeric partial requested Chinese font");
    }

    private static bool PartialRequestsChineseFont(
        Engine engine, string input, string lastOutput)
    {
        var resolution = engine.Full(input, lastOutput);
        return TextPolicies.NeedsChineseFont(resolution);
    }

    private static void ComponentPartialOutputIsScoped()
    {
        var engine = BuildEngine(("進捗", "进度"));
        var full = engine.Full("進捗");
        var partial = engine.Full("进", full.Output);
        Check(partial.Kind == ResolutionKind.PartialOutput,
            "same-component prefix classified as " + partial.Kind);
        Check(partial.Output == "进", "partial output changed");
        Check(TextPolicies.NeedsChineseFont(partial), "Han partial did not request Chinese font");
        Check(!TextPolicies.ShouldDump(partial), "partial output was dumped");

        var otherComponent = engine.Full("进");
        Check(otherComponent.Kind == ResolutionKind.Untranslated,
            "prefix leaked to another component: " + otherComponent.Kind);
        Check(!TextPolicies.NeedsChineseFont(otherComponent),
            "other component requested Chinese font");
    }

    private static void SetTextPolicyProtectsSourcePrefixes()
    {
        var engine = BuildEngine(
            ("テスト", "测试"),
            ("テスト中", "测试中"),
            ("は", "哈"));

        var prefixed = engine.SetText("テスト");
        Check(prefixed.Kind == ResolutionKind.Untranslated,
            "prefixed source was translated in SetText: " + prefixed.Kind);
        var full = engine.Full("テスト");
        Check(full.Output == "测试", "full policy did not translate: " + full.Output);

        var shortSource = engine.SetText("は");
        Check(shortSource.Kind == ResolutionKind.Untranslated,
            "short source was translated in SetText: " + shortSource.Kind);
    }

    private static void SetTextPolicySkipsFuzzyTemplates()
    {
        var engine = BuildEngine(("{0}円", "{0}日元"));
        var setText = engine.SetText("922円");
        Check(setText.Kind == ResolutionKind.Untranslated,
            "SetText used template matching: " + setText.Kind);
        var full = engine.Full("922円");
        Check(full.Output == "922日元", "full policy template output " + full.Output);
    }

    private static void TipsWrapperWorks()
    {
        var engine = BuildEngine(("進捗", "进度"));
        var resolution = engine.Full("TIPS: 進捗");
        Check(resolution.Kind == ResolutionKind.Translated,
            "expected Translated, got " + resolution.Kind);
        Check(resolution.Output == "TIPS: 进度", "unexpected TIPS output " + resolution.Output);
        Check(resolution.Rule == MatchRule.Tips, "expected Tips rule");
        var known = engine.Full("TIPS: 进度", "TIPS: 进度");
        Check(known.Kind == ResolutionKind.KnownOutput,
            "TIPS output was not recognized: " + known.Kind);
    }

    private static void IgnoredTechnicalStringsAreSkipped()
    {
        var engine = BuildEngine(("進捗", "进度"));
        var ignored = engine.Full("12.3% | 痛みしきい値: 50 | LVL: 1");
        Check(ignored.Kind == ResolutionKind.Ignored,
            "technical string was not ignored: " + ignored.Kind);
        Check(!TextPolicies.NeedsChineseFont(ignored), "ignored string requested Chinese font");
        Check(!TextPolicies.ShouldDump(ignored), "ignored string was dumped");
    }

    private static void TemplateCaptureTranslationWorks()
    {
        var engine = BuildEngine(
            ("上機嫌", "心情大好"),
            ("状態：{0}", "状态：{0}"),
            ("小物", "小物件"));

        var translated = engine.Full("状態：上機嫌");
        Check(translated.Output == "状态：心情大好",
            "captured value was not translated: " + translated.Output);
        Check(translated.Rule == MatchRule.Template, "expected Template rule");

        var protectedOutput = engine.Full("状態：小物件");
        Check(protectedOutput.Output == "状态：小物件",
            "known output inside capture was translated again: " + protectedOutput.Output);
    }

    private static void RuntimeOutputRegistryIsBounded()
    {
        var registry = new RuntimeOutputRegistry(2);
        registry.Add("a");
        registry.Add("b");
        registry.Add("c");
        Check(registry.Count == 2, "registry exceeded capacity: " + registry.Count);
        Check(!registry.Contains("a"), "oldest entry was not evicted");
        Check(registry.Contains("b") && registry.Contains("c"), "live entries lost");
        registry.Add("b");
        registry.Add("d");
        Check(registry.Contains("b"), "touched entry was evicted");
        Check(!registry.Contains("c"), "least recently used entry was not evicted");
    }

    private static void FontMetricsNormalizeToCommonScale()
    {
        Check(FontVerticalMetrics.TryNormalize(
            97.725105f, 53.672855f, -13.552247f, 45f, 29f, 0f,
            0f, 0f, 0f, 0f, 0f, 0f, 0f, 61f, 1f, out var yumin),
            "yumin metrics rejected");
        Check(Approximately(yumin.LineHeight, 97.725105f / 61f, 0.00001f),
            "yumin normalized line height " + yumin.LineHeight);

        var scaled = yumin.ScaleFor(48f, 1f);
        Check(Approximately(scaled.LineHeight, 97.725105f * 48f / 61f, 0.0001f),
            "scaled line height " + scaled.LineHeight);
        Check(Approximately(scaled.AscentLine, 53.672855f * 48f / 61f, 0.0001f),
            "scaled ascent line " + scaled.AscentLine);

        Check(FontVerticalMetrics.TryNormalize(
            71.28f, 51.6f, -15.36f, 36f, 25f, 0f,
            0f, 0f, 0f, 0f, 0f, 0f, 0f, 48f, 1f, out var mplus),
            "mplus metrics rejected");
        Check(!Approximately(mplus.LineHeight, yumin.LineHeight, 0.01f),
            "different normalized line heights collapsed");
        Check(!FontVerticalMetrics.TryNormalize(
            1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f,
            0f, 1f, out _),
            "zero point size accepted");
    }

    private static void FontMetricSignaturesGroupMatchingMetrics()
    {
        Check(FontVerticalMetrics.TryNormalize(
            97.725105f, 53.672855f, -13.552247f, 45f, 29f, 0f,
            0f, 0f, 0f, 0f, 0f, 0f, 0f, 61f, 1f, out var first),
            "first metrics rejected");
        Check(FontVerticalMetrics.TryNormalize(
            97.725105f, 53.672855f, -13.552247f, 45f, 29f, 0f,
            0f, 0f, 0f, 0f, 0f, 0f, 0f, 122f, 2f, out var sameNormalized),
            "same normalized metrics rejected");
        Check(first.Signature() == sameNormalized.Signature(),
            "same normalized metrics have different signatures");

        Check(FontVerticalMetrics.TryNormalize(
            71.28f, 51.6f, -15.36f, 36f, 25f, 0f,
            0f, 0f, 0f, 0f, 0f, 0f, 0f, 48f, 1f, out var other),
            "other metrics rejected");
        Check(first.Signature() != other.Signature(),
            "different normalized metrics share a signature");
    }

    private static bool Approximately(float actual, float expected, float tolerance)
    {
        return Math.Abs(actual - expected) <= tolerance;
    }

    private static void FontSwitchPolicyDefersOnlyDuringRebuild()
    {
        Check(TextPolicies.ShouldDeferFontSwitch(true, true),
            "rebuild + font change should defer");
        Check(!TextPolicies.ShouldDeferFontSwitch(true, false),
            "rebuild without font change should not defer");
        Check(!TextPolicies.ShouldDeferFontSwitch(false, true),
            "normal font change should not defer");
        Check(!TextPolicies.ShouldDeferFontSwitch(false, false),
            "no-op update should not defer");
    }

    private sealed class FakeQueuedItem
    {
        public int Id;
    }

    private static void DeferredQueueDeduplicatesAndDrains()
    {
        var queue = new DeferredQueue<FakeQueuedItem>(item => item.Id);
        var first = new FakeQueuedItem { Id = 1 };
        var duplicate = new FakeQueuedItem { Id = 1 };
        var second = new FakeQueuedItem { Id = 2 };
        Check(!queue.Enqueue(null), "null item was queued");
        Check(queue.Enqueue(first), "first item was not queued");
        Check(!queue.Enqueue(duplicate), "duplicate key was queued");
        Check(queue.Enqueue(second), "second item was not queued");
        Check(queue.Count == 2, "unexpected queue count " + queue.Count);

        var drained = queue.Drain();
        Check(drained.Length == 2, "unexpected drained count " + drained.Length);
        Check(drained[0] == first && drained[1] == second, "queue order changed");
        Check(queue.Count == 0, "queue not empty after drain");
        Check(queue.Enqueue(first), "queue could not be reused after drain");
        Check(queue.Drain().Length == 1, "reused queue did not drain");

        var broken = new DeferredQueue<FakeQueuedItem>(
            _ => throw new InvalidOperationException("key failure"));
        Check(!broken.Enqueue(first), "key failure was not ignored");
    }

    private static void CompositionTranslatesKnownSegments()
    {
        var engine = BuildEngine(
            ("上機嫌", "心情大好"),
            ("選択肢ボーナス", "选项奖励"));
        var resolution = engine.Full("上機嫌/選択肢ボーナス");
        Check(resolution.Kind == ResolutionKind.Translated,
            "expected Translated, got " + resolution.Kind);
        Check(resolution.Output == "心情大好/选项奖励",
            "unexpected composition output " + resolution.Output);
        Check(resolution.Rule == MatchRule.Composition,
            "expected Composition rule, got " + resolution.Rule);
    }

    private static void CompositionRejectsUncoveredJapanese()
    {
        var engine = BuildEngine(
            ("上機嫌", "心情大好"),
            ("選択肢ボーナス", "选项奖励"));
        var resolution = engine.Full("上機嫌/選択");
        Check(resolution.Kind == ResolutionKind.Untranslated,
            "partial composition was accepted: " + resolution.Kind);
        Check(resolution.Output == "上機嫌/選択",
            "unexpected output " + resolution.Output);
    }

    private static void MealMessageUsesChineseWordOrder()
    {
        var engine = BuildEngine(
            ("焼き魚", "烤鱼"),
            ("絶品", "绝品"));
        var resolution = engine.Full("焼き魚を食べた。絶品");
        Check(resolution.Output == "吃了烤鱼。绝品",
            "unexpected meal output " + resolution.Output);
        Check(resolution.Rule == MatchRule.Meal,
            "expected Meal rule, got " + resolution.Rule);
    }

    private static void RuntimeEmphasisAliasWorks()
    {
        var engine = BuildEngine(
            ("<em>危険</em>", "<em>危险</em>"));
        var resolution = engine.Full("<color=#FFB3D4>危険</color>");
        Check(resolution.Kind == ResolutionKind.Translated,
            "expected Translated, got " + resolution.Kind);
        Check(resolution.Output == "<color=#FFB3D4>危险</color>",
            "unexpected alias output " + resolution.Output);
        Check(resolution.Rule == MatchRule.Alias,
            "expected Alias rule, got " + resolution.Rule);
    }

    private static void HanDetectionCoversSupplementaryPlanes()
    {
        Check(TextScript.ContainsHan("进度"), "basic Han not detected");
        Check(TextScript.ContainsHan("\U00020000"), "Ext B Han not detected");
        Check(!TextScript.ContainsHan("9"), "digit treated as Han");
        Check(!TextScript.ContainsHan("こんにちは"), "kana treated as Han");
    }

    private static void IdentityTranslationsResolveStably()
    {
        var engine = BuildEngine(("好感度", "好感度"), ("12件", "12件"));
        var first = engine.Full("好感度");
        Check(first.Output == "好感度", "identity translation changed");
        Check(first.Kind == ResolutionKind.KnownOutput,
            "identity output classified as " + first.Kind);
        Check(TextPolicies.NeedsChineseFont(first), "identity Han output did not request Chinese font");
        Check(!TextPolicies.ShouldDump(first), "identity output was dumped");
    }

    private static void ComponentLastOutputRecognized()
    {
        var engine = BuildEngine(("{0}円", "{0}日元"));
        var resolution = engine.Full("922日元", "922日元");
        Check(resolution.Kind == ResolutionKind.KnownOutput,
            "last output was not recognized: " + resolution.Kind);
        Check(resolution.Output == "922日元", "last output changed");
    }

    private static void AllCommittedOutputsAreIdempotent()
    {
        var repo = FindRepoRoot();
        var catalog = TranslationCatalog.Load(
            Path.Combine(repo, "translations", "zh-CN"));
        Check(catalog.Count > 0, "no committed translations found");
        var engine = new Engine(catalog, 10000);

        foreach (var pair in catalog.Entries)
        {
            var source = engine.RunPipelineStep(pair.Key);
            var second = engine.Full(source.Output);
            Check(second.Output == source.Output,
                "output changed for source " + pair.Key + ": " +
                source.Output + " -> " + second.Output);

            var third = engine.Full(second.Output);
            Check(third.Output == second.Output,
                "third pass changed source " + pair.Key + ": " +
                second.Output + " -> " + third.Output);
        }

        foreach (var output in catalog.KnownOutputs)
        {
            var known = engine.Full(output);
            Check(known.Kind == ResolutionKind.KnownOutput,
                "committed output was not recognized: " + output);
            Check(known.Output == output, "committed output changed: " + output);
        }
    }

    private static void CommittedOverlapsAreIdentityOnly()
    {
        var repo = FindRepoRoot();
        var catalog = TranslationCatalog.Load(
            Path.Combine(repo, "translations", "zh-CN"));
        foreach (var pair in catalog.Entries)
        {
            if (!catalog.IsKnownOutput(pair.Key))
            {
                continue;
            }

            Check(pair.Value == pair.Key,
                "source/output collision with different translation: " +
                pair.Key + " -> " + pair.Value);
        }
    }

    private static Engine BuildEngine(params (string Source, string Text)[] entries)
    {
        var pairs = entries
            .Select(entry => new KeyValuePair<string, string>(entry.Source, entry.Text))
            .ToList();
        var warnings = new List<string>();
        var catalog = TranslationCatalog.FromEntries(pairs, warnings.Add);
        Check(warnings.Count == 0, "unexpected catalogue warnings: " + string.Join("; ", warnings));
        return new Engine(catalog);
    }

    private static string FindRepoRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "translations", "zh-CN")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }
        }

        throw new InvalidOperationException("Could not locate translations/zh-CN from working directory or test binary path.");
    }

    private static void Run(string name, Action action)
    {
        try
        {
            action();
            _passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception e)
        {
            _failed++;
            Console.WriteLine("FAIL " + name + ": " + e.Message);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
