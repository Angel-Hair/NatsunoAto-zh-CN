using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace NatsunoAtoZh;

[BepInPlugin(Guid, PluginName, PluginVersion)]
public sealed class Plugin : BasePlugin
{
    public const string Guid = "natsunoato.zh";
    public const string PluginName = "NatsunoAto Chinese Localization";
    public const string PluginVersion = "0.3.0";

    internal static ManualLogSource Logger;
    internal static string PluginDir;
    internal static ConfigEntry<bool> Enabled;
    internal static ConfigEntry<bool> DumpUntranslated;
    internal static ConfigEntry<float> SweepInterval;
    internal static ConfigEntry<bool> FontDebug;
    internal static ConfigEntry<string> FontPath;
    internal static ConfigEntry<bool> TextDebug;

    internal static FontService Fonts;
    internal static TranslationCatalog Catalog;
    internal static TextMatcher Matcher;
    internal static RuntimeOutputRegistry RuntimeOutputs;
    internal static TextResolver Resolver;
    internal static ComponentStateStore States;
    internal static TextPipeline Pipeline;

    public override void Load()
    {
        Logger = Log;
        PluginDir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        if (string.IsNullOrEmpty(PluginDir))
        {
            PluginDir = Path.Combine(Paths.PluginPath, "NatsunoAtoZh");
        }

        Enabled = Config.Bind("General", "Enabled", true,
            "Enable runtime text translation.");
        DumpUntranslated = Config.Bind("General", "DumpUntranslated", true,
            "Write unmatched display strings to dump/untranslated.tsv.");
        SweepInterval = Config.Bind("General", "SweepIntervalSeconds", 2.0f,
            "Seconds between sweeps of already-created text components.");
        FontDebug = Config.Bind("Font", "Debug", false,
            "Log each font candidate, font switch and glyph check.");
        FontPath = Config.Bind("Font", "Path", "",
            "Optional TTF/OTF/TTC font file. Empty uses the bundled Noto Sans SC.");
        TextDebug = Config.Bind("Text", "Debug", false,
            "Log the first translation of each text component with its hierarchy path.");

        Logger.LogInfo("NatsunoAtoZh loaded from " + PluginDir);
        Logger.LogInfo("Unity " + Application.unityVersion + ", game " + Application.productName);
        if (!string.Equals(Application.unityVersion, "2022.3.22f1", StringComparison.Ordinal))
        {
            Logger.LogWarning("Plugin was built for Unity 2022.3.22f1; hooks may need adjustments.");
        }

        var translationsDir = Path.Combine(PluginDir, "translations", "zh-CN");
        Catalog = TranslationCatalog.Load(
            translationsDir,
            message => Logger.LogWarning(message));
        Logger.LogInfo("Translations loaded: " + Catalog.Count +
            " (unique source strings: " + Catalog.Count + ")");
        if (Catalog.Count == 0)
        {
            Logger.LogWarning("No translation JSONL found under " + translationsDir);
        }

        Dumper.Initialize(Path.Combine(PluginDir, "dump", "untranslated.tsv"), Logger);
        Logger.LogInfo("Unmatched dump: " + Dumper.Path);
        FontDiagnostics.Initialize(Path.Combine(PluginDir, "dump"), Logger, FontDebug.Value);
        TextDiagnostics.Initialize(Logger, TextDebug.Value);

        RuntimeOutputs = new RuntimeOutputRegistry();
        Matcher = new TextMatcher(Catalog, RuntimeOutputs);
        Resolver = new TextResolver(Catalog, Matcher, RuntimeOutputs);
        States = new ComponentStateStore();

        Fonts = new FontService(Logger, PluginDir, FontPath.Value, Catalog);
        Fonts.TryInitialize();
        Pipeline = new TextPipeline(Resolver, States, Fonts, Catalog, RuntimeOutputs);
        TextHooks.Apply(Logger);

        ClassInjector.RegisterTypeInIl2Cpp<Runner>();
        var runnerObject = new GameObject("NatsunoAtoZh");
        UnityEngine.Object.DontDestroyOnLoad(runnerObject);
        runnerObject.hideFlags = HideFlags.HideAndDontSave;
        runnerObject.AddComponent<Runner>();
    }
}
