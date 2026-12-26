using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx.Logging;

namespace NatsunoAtoZh;

internal static class Dumper
{
    private static readonly HashSet<string> Seen = new HashSet<string>(StringComparer.Ordinal);
    private static readonly object Gate = new object();
    private static bool _enabled;
    private static string _path;
    private static ManualLogSource _log;

    public static string Path => _path ?? "";

    public static void Initialize(string path, ManualLogSource logger)
    {
        _path = path;
        _log = logger;
        _enabled = true;
        try
        {
            var directory = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }
        catch (Exception e)
        {
            _enabled = false;
            logger?.LogWarning("Could not create dump directory: " + e.Message);
        }
    }

    public static bool Enabled
    {
        get => _enabled && Plugin.DumpUntranslated != null && Plugin.DumpUntranslated.Value;
        set => _enabled = value;
    }

    public static void Dump(string kind, string source)
    {
        if (!Enabled || string.IsNullOrEmpty(source) ||
            TranslationStore.IsIgnoredText(source) ||
            !TranslationStore.LooksJapanese(source) ||
            TranslationStore.IsKnownTranslation(source))
        {
            return;
        }

        if (source.Length > 4000)
        {
            source = source.Substring(0, 4000);
        }

        var line = kind + "\t" + Escape(source);
        lock (Gate)
        {
            if (!Seen.Add(line))
            {
                return;
            }

            try
            {
                File.AppendAllText(_path, line + "\n", new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                _log?.LogWarning("Dump write failed: " + e.Message);
            }
        }
    }

    private static string Escape(string value)
    {
        return value.Replace("\\", "\\\\").Replace("\t", "\\t")
            .Replace("\r", "\\r").Replace("\n", "\\n");
    }
}
