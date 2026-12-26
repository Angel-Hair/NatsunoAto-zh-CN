using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Logging;
using UnityEngine;

namespace NatsunoAtoZh;

internal enum FontSourceKind
{
    Override,
    Bundled,
    Plugin,
    System,
    OsFontName,
}

internal sealed class FontCandidate
{
    public Font Font;
    public string Label;
    public FontSourceKind Kind;
}

internal sealed class FontSourceResolver
{
    private static readonly string[] SystemFontFiles =
    {
        "Deng.ttf", "msyh.ttc", "msyh.ttf", "simhei.ttf", "simsun.ttc",
        "NotoSansSC-VF.ttf",
    };
    private static readonly string[] SystemFontNames =
    {
        "Microsoft YaHei", "DengXian", "SimHei", "SimSun",
        "Noto Sans SC", "Source Han Sans SC",
    };

    private readonly ManualLogSource _log;
    private readonly string _pluginDir;
    private readonly string _overridePath;

    public FontSourceResolver(ManualLogSource log, string pluginDir, string overridePath)
    {
        _log = log;
        _pluginDir = pluginDir;
        _overridePath = overridePath;
    }

    public IEnumerable<FontCandidate> Enumerate()
    {
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(_overridePath))
        {
            var path = _overridePath;
            if (!Path.IsPathRooted(path))
            {
                path = Path.Combine(_pluginDir, path);
            }

            if (!File.Exists(path))
            {
                FontDiagnostics.Warn("Configured font path does not exist: " + path);
            }

            if (TryLoadPath(path, FontSourceKind.Override, seenPaths, out var candidate))
            {
                yield return candidate;
            }
        }

        foreach (var candidate in EnumeratePluginFonts(seenPaths))
        {
            yield return candidate;
        }

        foreach (var file in EnumerateSystemFonts())
        {
            if (TryLoadPath(file, FontSourceKind.System, seenPaths, out var candidate))
            {
                yield return candidate;
            }
        }

        foreach (var name in SystemFontNames)
        {
            if (!seenNames.Add(name))
            {
                continue;
            }

            if (TryLoadName(name, out var candidate))
            {
                yield return candidate;
            }
        }
    }

    private IEnumerable<FontCandidate> EnumeratePluginFonts(HashSet<string> seenPaths)
    {
        var fontsDirectory = Path.Combine(_pluginDir, "fonts");
        if (!Directory.Exists(fontsDirectory))
        {
            yield break;
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(fontsDirectory)
                .Where(IsFontFile)
                .OrderBy(path =>
                    string.Equals(Path.GetFileName(path), "NotoSansSC-Regular.ttf",
                        StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception e)
        {
            FontDiagnostics.Debug("Could not enumerate plugin fonts: " + e.Message);
            yield break;
        }

        var bundled = Path.GetFullPath(Path.Combine(fontsDirectory, "NotoSansSC-Regular.ttf"));
        foreach (var file in files)
        {
            var fullPath = Path.GetFullPath(file);
            var kind = string.Equals(fullPath, bundled, StringComparison.OrdinalIgnoreCase)
                ? FontSourceKind.Bundled
                : FontSourceKind.Plugin;
            if (TryLoadPath(fullPath, kind, seenPaths, out var candidate))
            {
                yield return candidate;
            }
        }
    }

    private IEnumerable<string> EnumerateSystemFonts()
    {
        string fontDirectory;
        try
        {
            fontDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        }
        catch
        {
            yield break;
        }

        if (string.IsNullOrEmpty(fontDirectory))
        {
            yield break;
        }

        foreach (var name in SystemFontFiles)
        {
            var path = Path.Combine(fontDirectory, name);
            if (File.Exists(path))
            {
                yield return path;
            }
        }
    }

    private bool TryLoadPath(
        string path, FontSourceKind kind, HashSet<string> seenPaths, out FontCandidate candidate)
    {
        candidate = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch
        {
            return false;
        }

        if (!File.Exists(fullPath) || !seenPaths.Add(fullPath))
        {
            return false;
        }

        Font font = null;
        string method = null;

        try
        {
            var candidateFont = new Font(fullPath);
            if (candidateFont != null)
            {
                font = candidateFont;
                method = "Font(path)";
            }
        }
        catch (Exception e)
        {
            FontDiagnostics.Debug("Font(path) failed for " + fullPath + ": " + e.Message);
        }

        if (font == null)
        {
            try
            {
                var candidateFont = new Font();
                Font.Internal_CreateFontFromPath(candidateFont, fullPath);
                if (candidateFont != null)
                {
                    font = candidateFont;
                    method = "Internal_CreateFontFromPath";
                }
            }
            catch (Exception e)
            {
                FontDiagnostics.Debug("Internal_CreateFontFromPath failed for " + fullPath + ": " + e.Message);
            }
        }

        if (font == null)
        {
            FontDiagnostics.Debug("Font candidate could not be loaded: " + fullPath);
            return false;
        }

        candidate = new FontCandidate
        {
            Font = font,
            Label = KindLabel(kind) + ":" + fullPath + " [" + method + "]",
            Kind = kind,
        };
        FontDiagnostics.Debug("Font candidate loaded: " + candidate.Label);
        return true;
    }

    private bool TryLoadName(string name, out FontCandidate candidate)
    {
        candidate = null;
        try
        {
            var font = new Font(name);
            if (font == null)
            {
                return false;
            }

            candidate = new FontCandidate
            {
                Font = font,
                Label = "os-font:" + name,
                Kind = FontSourceKind.OsFontName,
            };
            FontDiagnostics.Debug("Font candidate loaded: " + candidate.Label);
            return true;
        }
        catch (Exception e)
        {
            FontDiagnostics.Debug("OS font failed (" + name + "): " + e.Message);
            return false;
        }
    }

    private static string KindLabel(FontSourceKind kind)
    {
        return kind switch
        {
            FontSourceKind.Override => "override",
            FontSourceKind.Bundled => "bundled",
            FontSourceKind.Plugin => "plugin",
            FontSourceKind.System => "system",
            FontSourceKind.OsFontName => "os-font",
            _ => "font",
        };
    }

    private static bool IsFontFile(string path)
    {
        var extension = Path.GetExtension(path);
        return string.Equals(extension, ".ttf", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(extension, ".otf", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(extension, ".ttc", StringComparison.OrdinalIgnoreCase);
    }

}
