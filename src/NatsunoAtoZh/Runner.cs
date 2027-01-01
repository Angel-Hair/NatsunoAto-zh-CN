using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NatsunoAtoZh;

public class Runner : MonoBehaviour
{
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
                    Plugin.States?.ClearSweepCache();
                    _nextSweep = 0f;
                    Plugin.Logger?.LogInfo("[font] Chinese font ready; re-scanning all texts.");
                }
            }
            else
            {
                _fontWasReady = false;
            }
        }

        Plugin.Pipeline?.ProcessDeferred();

        if (Time.unscaledTime < _nextSweep)
        {
            return;
        }

        _nextSweep = Time.unscaledTime + Math.Max(0.5f, Plugin.SweepInterval.Value);
        SweepTmp();
        SweepUiText();
        Plugin.States?.Prune();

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
                var state = Plugin.States?.Get(text);
                if (state == null)
                {
                    continue;
                }

                var current = text.text;
                var fontId = GetFontId(text.font);
                if (state.IsSweepUnchanged(current, fontId))
                {
                    continue;
                }

                if (string.IsNullOrEmpty(current))
                {
                    state.LastOutput = null;
                    state.RememberSweep(current, fontId);
                    continue;
                }

                Plugin.Pipeline?.ApplySweep(text);
                state.RememberSweep(text.text, GetFontId(text.font));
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
                var state = Plugin.States?.Get(text);
                if (state == null)
                {
                    continue;
                }

                var current = text.text;
                var fontId = GetFontId(text.font);
                if (state.IsSweepUnchanged(current, fontId))
                {
                    continue;
                }

                if (string.IsNullOrEmpty(current))
                {
                    state.LastOutput = null;
                    state.RememberSweep(current, fontId);
                    continue;
                }

                Plugin.Pipeline?.ApplyLegacySweep(text);
                state.RememberSweep(text.text, GetFontId(text.font));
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
