using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using TMPro;

namespace NatsunoAtoZh;

internal static class TextHooks
{
    private const string HarmonyId = "natsunoato.zh.text";

    public static void Apply(ManualLogSource logger)
    {
        var harmony = new Harmony(HarmonyId);
        var patched = new HashSet<MethodBase>();
        var ok = 0;
        var failed = 0;

        void TryPatch(MethodBase method, string prefixName)
        {
            if (method == null)
            {
                failed++;
                logger?.LogWarning("Hook target not found: " + prefixName);
                return;
            }

            // Patching virtual IL2CPP methods (notably TMP_Text.set_text) through
            // HarmonyX can make the detour call itself and overflow the stack.
            // Direct TMP text-property writes are covered by OnEnable and the
            // periodic sweep instead.
            if (method.IsVirtual)
            {
                failed++;
                logger?.LogWarning("Refusing to patch virtual method: " +
                    method.DeclaringType?.FullName + "." + method.Name);
                return;
            }

            if (!patched.Add(method))
            {
                return;
            }

            try
            {
                var prefix = typeof(TextHooks).GetMethod(
                    prefixName, BindingFlags.Public | BindingFlags.Static);
                if (prefix == null)
                {
                    throw new MissingMethodException(prefixName);
                }

                harmony.Patch(method, prefix: new HarmonyMethod(prefix));
                ok++;
            }
            catch (Exception e)
            {
                failed++;
                logger?.LogWarning("Hook failed for " + method.DeclaringType?.Name + "." +
                    method.Name + ": " + e.Message);
            }
        }

        void TryPatchPostfix(MethodBase method, string postfixName)
        {
            if (method == null)
            {
                failed++;
                logger?.LogWarning("Hook target not found: " + postfixName);
                return;
            }

            if (!patched.Add(method))
            {
                return;
            }

            try
            {
                var postfix = typeof(TextHooks).GetMethod(
                    postfixName, BindingFlags.Public | BindingFlags.Static);
                if (postfix == null)
                {
                    throw new MissingMethodException(postfixName);
                }

                harmony.Patch(method, postfix: new HarmonyMethod(postfix));
                ok++;
            }
            catch (Exception e)
            {
                failed++;
                logger?.LogWarning("Postfix failed for " + method.DeclaringType?.Name + "." +
                    method.Name + ": " + e.Message);
            }
        }

        // TMP_Text.SetText(string, ...) overloads are non-virtual; direct
        // text-property writes are picked up by OnEnable and the sweep.
        foreach (var method in typeof(TMP_Text).GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (method.Name != "SetText")
            {
                continue;
            }

            var parameters = method.GetParameters();
            if (parameters.Length > 0 && parameters[0].ParameterType == typeof(string))
            {
                TryPatch(method, nameof(PrefixTmpSetText));
            }
        }

        // TMP parses the text on its way to layout. This non-virtual entry
        // covers direct text-property writes without touching the virtual
        // TMP_Text.set_text setter.
        TryPatch(AccessTools.Method(typeof(TMP_Text), "ParseInputText"),
            nameof(PrefixTmpParseInputText));

        // PixelCrushers Dialogue System text fields (subtitles, menu buttons,
        // speaker nameplates). Translate before the typewriter sees the text.
        // The class lives in Assembly-CSharp-firstpass under PixelCrushers.
        TryPatch(AccessTools.PropertySetter(typeof(PixelCrushers.UITextField), "text"),
            nameof(PrefixDialogueText));

        // Serialized prefab text never goes through set_text. Translate it as
        // soon as the component is enabled instead of waiting for the sweep.
        TryPatchPostfix(AccessTools.Method(typeof(TextMeshProUGUI), "OnEnable"),
            nameof(PostfixTmpUguiOnEnable));
        TryPatchPostfix(AccessTools.Method(typeof(TextMeshPro), "OnEnable"),
            nameof(PostfixTmpOnEnable));

        logger?.LogInfo("Text hooks applied: " + ok + " succeeded, " + failed + " failed");
    }

    public static void PostfixTmpUguiOnEnable(TextMeshProUGUI __instance)
    {
        TranslateNow(__instance);
    }

    public static void PostfixTmpOnEnable(TextMeshPro __instance)
    {
        TranslateNow(__instance);
    }

    private static void TranslateNow(TMP_Text text)
    {
        try
        {
            TextApplier.ApplyTmp(
                text, MatchMode.Sweep, "onenable",
                refresh: true, TmpVerifyMode.ChineseOnly, dump: true);
        }
        catch
        {
            // A component may be mid-destruction; the periodic sweep will retry.
        }
    }

    public static void PrefixTmpSetText(TMP_Text __instance, ref string sourceText)
    {
        TextApplier.ApplySetText(__instance, ref sourceText, "settext");
    }

    public static void PrefixTmpParseInputText(TMP_Text __instance)
    {
        if (__instance == null || Plugin.Enabled == null || !Plugin.Enabled.Value)
        {
            return;
        }

        try
        {
            var inputSource = __instance.m_inputSource;
            if (inputSource != TMP_Text.TextInputSources.TextString &&
                inputSource != TMP_Text.TextInputSources.TextInputBox)
            {
                return;
            }

            TextApplier.ApplyTmp(
                __instance, MatchMode.Sweep, "parse",
                refresh: false, TmpVerifyMode.None, dump: false);
        }
        catch
        {
            // The periodic sweep remains the fallback for components caught
            // mid-destruction or during unusual layout states.
        }
    }

    public static void PrefixDialogueText(PixelCrushers.UITextField __instance, ref string value)
    {
        TextApplier.ApplyFieldText(__instance, ref value);
    }
}
