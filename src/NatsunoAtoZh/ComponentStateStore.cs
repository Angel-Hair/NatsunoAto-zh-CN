using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace NatsunoAtoZh;

internal sealed class ComponentTextState
{
    public Component Owner;
    public string LastOutput;

    public bool HasSweepCache;
    public string SweepText;
    public int SweepFontId;

    public bool HasFontBinding;
    public TMP_FontAsset OriginalFont;
    public Material OriginalMaterial;
    public TMP_FontAsset AppliedChineseFont;

    public bool IsSweepUnchanged(string text, int fontId)
    {
        return HasSweepCache &&
               SweepText == text &&
               SweepFontId == fontId;
    }

    public void RememberSweep(string text, int fontId)
    {
        HasSweepCache = true;
        SweepText = text;
        SweepFontId = fontId;
    }

    public void ClearSweepCache()
    {
        HasSweepCache = false;
        SweepText = null;
        SweepFontId = 0;
    }

    public void ClearFontBinding()
    {
        HasFontBinding = false;
        OriginalFont = null;
        OriginalMaterial = null;
        AppliedChineseFont = null;
    }
}

internal sealed class ComponentStateStore
{
    private readonly Dictionary<int, ComponentTextState> _states =
        new Dictionary<int, ComponentTextState>();

    public int Count => _states.Count;

    public ComponentTextState Get(Component owner)
    {
        if (owner == null)
        {
            return null;
        }

        var id = owner.GetInstanceID();
        if (_states.TryGetValue(id, out var state) &&
            state.Owner != null &&
            state.Owner.GetInstanceID() == id)
        {
            return state;
        }

        state = new ComponentTextState { Owner = owner };
        _states[id] = state;
        return state;
    }

    public ComponentTextState Find(Component owner)
    {
        if (owner == null)
        {
            return null;
        }

        return _states.TryGetValue(owner.GetInstanceID(), out var state) ? state : null;
    }

    public void ClearSweepCache()
    {
        foreach (var state in _states.Values)
        {
            state.ClearSweepCache();
        }
    }

    public void Prune()
    {
        List<int> dead = null;
        foreach (var pair in _states)
        {
            if (pair.Value.Owner == null)
            {
                dead ??= new List<int>();
                dead.Add(pair.Key);
            }
        }

        if (dead == null)
        {
            return;
        }

        foreach (var id in dead)
        {
            _states.Remove(id);
        }
    }
}
