using System;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;

namespace NatsunoAtoZh;

internal static class TextDiagnostics
{
    private static readonly HashSet<string> Seen = new HashSet<string>(StringComparer.Ordinal);
    private static ManualLogSource _log;
    private static bool _debug;

    public static void Initialize(ManualLogSource log, bool debug)
    {
        _log = log;
        _debug = debug;
    }

    public static void Translation(string origin, Component owner, TextResolution resolution)
    {
        if (!_debug || Seen.Count >= 500)
        {
            return;
        }

        var where = FontDiagnostics.DescribeComponent(owner);
        var key = origin + "|" + where + "|" + resolution.Input + "|" + resolution.Kind;
        if (!Seen.Add(key))
        {
            return;
        }

        var rule = resolution.Rule == MatchRule.None ? "-" : resolution.Rule.ToString();
        _log?.LogInfo(
            "[text] " + origin + " " + resolution.Kind + "/" + rule + " " +
            where + ": " + Preview(resolution.Input) + " -> " +
            Preview(resolution.Output));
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
}
