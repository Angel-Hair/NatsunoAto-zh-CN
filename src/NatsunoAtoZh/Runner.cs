using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NatsunoAtoZh;

public class Runner : MonoBehaviour
{
    private sealed class TextState
    {
        public string Text;
        public int FontId;
    }

    private readonly Dictionary<int, TextState> _tmpStates = new Dictionary<int, TextState>();
    private readonly Dictionary<int, TextState> _uiTextStates = new Dictionary<int, TextState>();

    private float _nextSweep;
    private bool _fontWasReady;
    private bool _loggedTmpSweepError;
    private bool _loggedUiTextSweepError;
    private bool _initialSweepLogged;

    public Runner(IntPtr ptr) : base(ptr)
    {
    }

    private void Update()
    {
        if (Plugin.Enabled == null || !Plugin.Enabled.Value)
        {
            return;
        }

        var fonts = Plugin.Fonts;
        if (fonts != null)
        {
            if (!fonts.IsReady)
            {
                fonts.TryInitialize();
            }

            if (fonts.IsReady)
            {
                fonts.EnsureRegistered();
                if (!_fontWasReady)
                {
                    _fontWasReady = true;
                    ClearStates();
                    _nextSweep = 0f;
                    Plugin.Logger?.LogInfo("[font] Chinese font ready; re-scanning all texts.");
                }
            }
            else
            {
                _fontWasReady = false;
            }
        }

        if (Time.unscaledTime < _nextSweep)
        {
            return;
        }

        _nextSweep = Time.unscaledTime + Math.Max(0.5f, Plugin.SweepInterval.Value);
        SweepTmp();
        SweepUiText();
        fonts?.PruneBindings();

        if (!_initialSweepLogged)
        {
            _initialSweepLogged = true;
            Plugin.Logger.LogInfo("Initial text sweep complete.");
        }
    }

    private void SweepTmp()
    {
        TMP_Text[] objects;
        try
        {
            objects = Resources.FindObjectsOfTypeAll<TMP_Text>();
        }
        catch (Exception e)
        {
            if (!_loggedTmpSweepError)
            {
                _loggedTmpSweepError = true;
                Plugin.Logger.LogWarning("TMP sweep error: " + e.Message);
            }

            return;
        }

        foreach (var text in objects)
        {
            if (text == null)
            {
                continue;
            }

            try
            {
                var id = text.GetInstanceID();
                var current = text.text;
                var fontId = GetFontId(text.font);

                if (IsUnchanged(_tmpStates, id, current, fontId))
                {
                    continue;
                }

                if (string.IsNullOrEmpty(current))
                {
                    Remember(_tmpStates, id, current, fontId);
                    continue;
                }

                TextApplier.ApplyTmp(
                    text, MatchMode.Sweep, "sweep",
                    refresh: true, TmpVerifyMode.ChineseOrDebug, dump: true);
                Remember(_tmpStates, id, text.text, GetFontId(text.font));
            }
            catch (Exception e)
            {
                if (!_loggedTmpSweepError)
                {
                    _loggedTmpSweepError = true;
                    Plugin.Logger.LogWarning("TMP sweep error: " + e.Message);
                }
            }
        }
    }

    private void SweepUiText()
    {
        UnityEngine.UI.Text[] objects;
        try
        {
            objects = Resources.FindObjectsOfTypeAll<UnityEngine.UI.Text>();
        }
        catch (Exception e)
        {
            if (!_loggedUiTextSweepError)
            {
                _loggedUiTextSweepError = true;
                Plugin.Logger.LogWarning("UI Text sweep error: " + e.Message);
            }

            return;
        }

        foreach (var text in objects)
        {
            if (text == null)
            {
                continue;
            }

            try
            {
                var id = text.GetInstanceID();
                var current = text.text;
                var fontId = GetFontId(text.font);

                if (IsUnchanged(_uiTextStates, id, current, fontId))
                {
                    continue;
                }

                if (string.IsNullOrEmpty(current))
                {
                    Remember(_uiTextStates, id, current, GetFontId(text.font));
                    continue;
                }

                var original = current;
                TextLanguage.Resolve(current, MatchMode.Sweep, out var translated, out var chinese);
                if (translated != current)
                {
                    Guard.InTranslation = true;
                    try
                    {
                        text.text = translated;
                    }
                    finally
                    {
                        Guard.InTranslation = false;
                    }

                    current = translated;
                    TextDiagnostics.Translation("ui-sweep", text, original, translated);
                }

                if (!chinese)
                {
                    Dumper.Dump("legacy-sweep", current);
                }

                Remember(_uiTextStates, id, current, GetFontId(text.font));
            }
            catch (Exception e)
            {
                if (!_loggedUiTextSweepError)
                {
                    _loggedUiTextSweepError = true;
                    Plugin.Logger.LogWarning("UI Text sweep error: " + e.Message);
                }
            }
        }
    }

    private void ClearStates()
    {
        _tmpStates.Clear();
        _uiTextStates.Clear();
    }

    private static bool IsUnchanged(
        Dictionary<int, TextState> states, int id, string text, int fontId)
    {
        return states.TryGetValue(id, out var state) &&
               state.Text == text &&
               state.FontId == fontId;
    }

    private static void Remember(
        Dictionary<int, TextState> states, int id, string text, int fontId)
    {
        if (states.TryGetValue(id, out var state))
        {
            state.Text = text;
            state.FontId = fontId;
            return;
        }

        states[id] = new TextState
        {
            Text = text,
            FontId = fontId,
        };
    }

    private static int GetFontId(UnityEngine.Object font)
    {
        try
        {
            return font == null ? 0 : font.GetInstanceID();
        }
        catch
        {
            return 0;
        }
    }

}
