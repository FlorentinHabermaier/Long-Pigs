using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>One top-level UI module: its component type, the layer it lives on and its prefab / GameObject name.</summary>
public readonly struct LPUIModuleInfo
{
    public readonly Type Type;
    public readonly LPLayer Layer;
    public readonly string Name;

    private LPUIModuleInfo(Type type, LPLayer layer, string name)
    {
        Type = type;
        Layer = layer;
        Name = name;
    }

    /// <summary>Registry entry of module <typeparamref name="T"/>.</summary>
    public static LPUIModuleInfo Of<T>(LPLayer layer, string name) where T : Component =>
        new LPUIModuleInfo(typeof(T), layer, name);
}

/// <summary>
/// Registry of the top-level UI modules (one prefab each, <c>Assets/03_Prefabs/UI/&lt;Name&gt;.prefab</c>, instanced under
/// the "LP UI" canvas of Game.unity on the listed layer). The prefabs / scene are the source of truth and are edited in
/// the Unity editor; nothing is built from code. At runtime <see cref="Ensure{T}"/> only checks that the scene contains
/// them. Order = sibling order inside a layer (later draws on top). Child modules of a composite (top board, inventory,
/// hammer menu, building panels ...) are not listed: they are children inside their parent's prefab.
/// </summary>
public static class LPUIModules
{
    public const string MissingModuleMessage = "UI module missing from the scene - add its prefab from Assets/03_Prefabs/UI under the \"LP UI\" canvas of Game.unity (layer: see LPUIModules.All) and save the scene";

    public static readonly IReadOnlyList<LPUIModuleInfo> All = new[]
    {
        LPUIModuleInfo.Of<LPHud>(LPLayer.Hud, "HUD"),
        LPUIModuleInfo.Of<LPBanner>(LPLayer.Banner, "Banner"),
        LPUIModuleInfo.Of<LPOrderBoard>(LPLayer.HudBack, "OrderBoard"),
        LPUIModuleInfo.Of<LPBuildUI>(LPLayer.Hud, "BuildUI"),
        LPUIModuleInfo.Of<LPPanelHost>(LPLayer.Panels, "BuildingPanel"),
        LPUIModuleInfo.Of<LPButch>(LPLayer.Butch, "Butch"),
        LPUIModuleInfo.Of<LPCrisisPrompt>(LPLayer.Butch, "CrisisPrompt"),
        LPUIModuleInfo.Of<LPSettingsMenu>(LPLayer.Menu, "SettingsMenu"),
        LPUIModuleInfo.Of<LPInfoOverlay>(LPLayer.Menu, "InfoOverlay"),
        LPUIModuleInfo.Of<LPPauseMenu>(LPLayer.Menu, "PauseMenu"),
        LPUIModuleInfo.Of<LPEndScreen>(LPLayer.Menu, "EndScreen"),
        LPUIModuleInfo.Of<LPMainMenu>(LPLayer.Menu, "MainMenu"),
        LPUIModuleInfo.Of<LPConfirmView>(LPLayer.Modal, "Confirm"),
        LPUIModuleInfo.Of<LPCursorLabel>(LPLayer.Top, "CursorLabel"),
        LPUIModuleInfo.Of<LPTutorialPointer>(LPLayer.Top, "TutorialPointer"),
        LPUIModuleInfo.Of<LPTooltipView>(LPLayer.Top, "Tooltip"),
    };

    private static readonly HashSet<Type> warned = new HashSet<Type>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => warned.Clear();

    // ================================================================================================ runtime lookup

    /// <summary>The scene's instance of a registered module, or null (with an error) when it is not in the hierarchy.</summary>
    public static T Ensure<T>() where T : Component
    {
        var existing = UnityEngine.Object.FindAnyObjectByType<T>(FindObjectsInactive.Include);
        if (existing == null && warned.Add(typeof(T))) Debug.LogError("[" + typeof(T).Name + "] " + MissingModuleMessage);
        return existing;
    }
}
