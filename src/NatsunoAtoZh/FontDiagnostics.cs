using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx.Logging;
using UnityEngine;

namespace NatsunoAtoZh;

internal static class FontDiagnostics
{
    private static readonly object Gate = new object();
    private static readonly HashSet<string> SeenDump = new HashSet<string>(StringComparer.Ordinal);
    private static readonly HashSet<string> SeenLog = new HashSet<string>(StringComparer.Ordinal);
    private static ManualLogSource _log;
    private static string _path;
    private static bool _debug;

    public static bool DebugEnabled => _debug;

    public static void Initialize(string dumpDirectory, ManualLogSource logger, bool debug)
    {
        _log = logger;
        _debug = debug;
        _path = null;

        try
        {
            if (!string.IsNullOrEmpty(dumpDirectory))
            {
                Directory.CreateDirectory(dumpDirectory);
                _path = Path.Combine(dumpDirectory, "tofu.tsv");
            }
        }
        catch (Exception e)
        {
            logger?.LogWarning("Could not prepare glyph dump: " + e.Message);
        }
    }

    public static void Debug(string message)
    {
        if (_debug)
        {
            _log?.LogInfo("[font] " + message);
        }
    }

    public static void Info(string message)
    {
        _log?.LogInfo("[font] " + message);
    }

    public static void Warn(string message)
    {
        _log?.LogWarning("[font] " + message);
    }

    public static void ReportMissing(string kind, string missing, string source, Component owner)
    {
        if (string.IsNullOrEmpty(missing))
        {
            return;
        }

        var where = Describe(owner);
        var formatted = FormatCodepoints(missing);
        var key = kind + "\t" + formatted + "\t" + source + "\t" + where;

        if (SeenLog.Add(key))
        {
            Warn("Missing glyphs " + formatted + " in " + where + ": " + Preview(source));
        }

        if (string.IsNullOrEmpty(_path))
        {
            return;
        }

        lock (Gate)
        {
            if (!SeenDump.Add(key))
            {
                return;
            }

            try
            {
                File.AppendAllText(
                    _path,
                    kind + "\t" + formatted + "\t" + Escape(source) + "\t" + Escape(where) + "\n",
                    new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                if (SeenLog.Add("write-error"))
                {
                    Warn("Could not write glyph dump: " + e.Message);
                }
            }
        }
    }

    public static string FormatCodepoints(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        var count = 0;
        foreach (var character in value)
        {
            if (count++ >= 32)
            {
                builder.Append(" ...");
                break;
            }

            if (builder.Length > 0)
            {
                builder.Append(' ');
            }

            builder.Append("U+").Append(((int)character).ToString("X4"));
        }

        return builder.ToString();
    }

    public static string DescribeComponent(Component owner)
    {
        return Describe(owner);
    }

    private static string Describe(Component owner)
    {
        if (owner == null)
        {
            return "unknown";
        }

        try
        {
            var parts = new List<string>();
            var transform = owner.transform;
            while (transform != null && parts.Count < 10)
            {
                parts.Add(transform.name);
                transform = transform.parent;
            }

            parts.Reverse();
            return owner.GetType().Name + "@" + string.Join("/", parts);
        }
        catch
        {
            try
            {
                return owner.GetType().Name;
            }
            catch
            {
                return "unknown";
            }
        }
    }

    private static string Preview(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var singleLine = value.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
        return singleLine.Length <= 120 ? singleLine : singleLine.Substring(0, 120) + "...";
    }

    private static string Escape(string value)
    {
        return (value ?? string.Empty)
            .Replace("\\", "\\\\")
            .Replace("\t", "\\t")
            .Replace("\r", "\\r")
            .Replace("\n", "\\n");
    }
}
