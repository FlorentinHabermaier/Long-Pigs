using System;
using UnityEngine;

/// <summary>
/// Hover tooltips on any raycast-receiving UI object: static text (<see cref="Attach(GameObject, string)"/>, serialized
/// on an <see cref="LPTooltipSource"/>, which can also be set in the prefab) or live text (<see cref="Attach(GameObject, Func{string})"/>, runtime / Wire only). Shown after
/// 0.4 s (unscaled) next to the pointer by <see cref="LPTooltipView"/> (Top layer). Empty / null text = no tooltip.
/// </summary>
public static class LPTooltip
{
    public const float Delay = 0.4f;
    public const float MaxWidth = 420f;

    /// <summary>Static text, stored on the object's <see cref="LPTooltipSource"/> (added if missing).</summary>
    public static LPTooltipSource Attach(GameObject go, string text)
    {
        var src = Source(go);
        if (src == null) return null;
        src.StaticText = text;
        src.Provider = null;
        return src;
    }

    /// <summary>Live text provider (runtime only: delegates are not serialized).</summary>
    public static LPTooltipSource Attach(GameObject go, Func<string> text)
    {
        var src = Source(go);
        if (src != null) src.Provider = text;
        return src;
    }

    /// <summary>Hides the current tooltip at once (e.g. when a panel closes under the pointer).</summary>
    public static void HideNow() => LPTooltipView.HideCurrent();

    private static LPTooltipSource Source(GameObject go)
    {
        if (go == null) return null;
        var src = go.GetComponent<LPTooltipSource>();
        return src != null ? src : go.AddComponent<LPTooltipSource>();
    }
}
