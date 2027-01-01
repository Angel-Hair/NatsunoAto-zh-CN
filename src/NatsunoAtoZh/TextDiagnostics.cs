using System;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;

namespace NatsunoAtoZh;

internal static class TextDiagnostics
{
    private const int MaxDecisionEntries = 5000;
    private static readonly HashSet<string> Seen = new HashSet<string>(StringComparer.Ordinal);
    private static ManualLogSource _log;
    private static bool _debug;
    private static bool _limitLogged;

    public static void Initialize(ManualLogSource log, bool debug)
    {
        _log = log;
        _debug = debug;
        Seen.Clear();
        _limitLogged = false;
    }

    public static void Decision(
        string origin,
        Component owner,
        TextResolution resolution,
        bool needsChineseFont,
        bool deferred)
    {
        if (!_debug)
        {
            return;
        }

        if (Seen.Count >= MaxDecisionEntries)
        {
            if (!_limitLogged)
            {
                _limitLogged = true;
                _log?.LogInfo(
                    "[text] decision log limit reached (" + MaxDecisionEntries +
                    " entries); further entries suppressed.");
            }

            return;
        }

        var where = FontDiagnostics.DescribeComponent(owner);
        var key = origin + "|" + where + "|" + resolution.Input + "|" +
                  resolution.Kind + "|" + resolution.Rule + "|" +
                  (needsChineseFont ? "zh" : "orig") + "|" +
                  (deferred ? "deferred" : "now");
        if (!Seen.Add(key))
        {
            return;
        }

        var rule = resolution.Rule == MatchRule.None ? "-" : resolution.Rule.ToString();
        _log?.LogInfo(
            "[text] " + origin + " " + resolution.Kind + "/" + rule +
            " font=" + (needsChineseFont ? "zh" : "orig") +
            (deferred ? " deferred" : "") + " " +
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
