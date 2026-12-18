using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Shared parts of the full-screen menus (<see cref="LPPauseMenu"/>, <see cref="LPSettingsMenu"/>,
/// <see cref="LPInfoOverlay"/>, <see cref="LPEndScreen"/>, <see cref="LPMainMenu"/>):
///  * the menu gate (<see cref="Hold"/> / <see cref="Release"/>): InputGate.MenuOpen + a PauseService hold per open menu,
///  * runtime helpers (<see cref="FitFrame"/>, <see cref="PopIn"/>, <see cref="Clock"/>).
/// Prefab layout of every menu: an inactive full-screen "Content" (CanvasGroup) under the always-active module root;
/// showing a menu activates it and raises the module root above the other menus of the Menu layer.
/// </summary>
public static class LPMenu
{
    // ============================================================================================ menu gate

    private static readonly List<object> holders = new List<object>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => holders.Clear();

    /// <summary>A menu opens: InputGate.MenuOpen (shared by all menus) and a PauseService hold for <paramref name="owner"/>.</summary>
    public static void Hold(object owner, string label, Func<bool> isVisible)
    {
        if (owner == null) return;
        PruneHolders();
        if (!holders.Contains(owner)) holders.Add(owner);
        InputGate.MenuOpen = true;
        PauseService.Acquire(owner, label, isVisible);
    }

    /// <summary>A menu closes: releases its pause; MenuOpen drops when no menu holds it any more.</summary>
    public static void Release(object owner)
    {
        if (owner == null) return;
        holders.Remove(owner);
        PruneHolders();
        InputGate.MenuOpen = holders.Count > 0;
        PauseService.Release(owner);
    }

    private static void PruneHolders()
    {
        for (int i = holders.Count - 1; i >= 0; i--)
        {
            object o = holders[i];
            if (o == null || (o is UnityEngine.Object uo && uo == null)) holders.RemoveAt(i);
        }
    }

    /// <summary>Closes pause, settings and info (the end screen takes over).</summary>
    public static void CloseAll()
    {
        if (LPSettingsMenu.IsOpen) LPSettingsMenu.Instance.Hide();
        if (LPInfoOverlay.IsOpen) LPInfoOverlay.Instance.Hide();
        if (LPPauseMenu.IsOpen) LPPauseMenu.Instance.Hide();
    }

    // ============================================================================================ runtime

    /// <summary>Scales the design frame down from its baked scale to fit the canvas (UI scale above 100 %, narrow aspect).</summary>
    public static void FitFrame(RectTransform frame, LPRestPose rest)
    {
        Vector2 cs = LPUIRoot.CanvasSize;
        float k = 1f;
        if (cs.x > 1f && cs.y > 1f) k = Mathf.Min(1f, cs.x / LPKit.DesignWidth, cs.y / LPKit.DesignHeight);
        Vector3 target = rest.Scale * k;
        if (frame.localScale != target) frame.localScale = target;
    }

    /// <summary>Fade-in of the menu + small scale pop of its panel from its baked scale (unscaled time). No panel = fade only.</summary>
    public static void PopIn(CanvasGroup group, RectTransform panel = null, LPRestPose panelRest = default)
    {
        group.alpha = 0f;
        group.blocksRaycasts = true;
        group.interactable = true;
        LPAnim.Fade(group, 1f, 0.15f);
        if (panel != null) LPAnim.PopIn(panel, panelRest, 0.94f, 0.2f);
    }

    /// <summary>Run clock "12:41" (minutes may exceed 59: 20:00).</summary>
    public static string Clock(float seconds)
    {
        int s = Mathf.Max(0, Mathf.FloorToInt(seconds + 0.001f));
        return (s / 60) + ":" + (s % 60).ToString("00");
    }
}
