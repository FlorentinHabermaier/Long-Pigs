using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// UI 1.0 player pause and game speed (plan 1.2, port of the old GameSpeedUI logic). Non-visual component on the HUD
/// module root (part of the HUD prefab): the top board (<see cref="LPTopBoard"/>) draws the Pause /
/// Play buttons and listens to <see cref="Changed"/>.
///
///  * Pause button / Space: toggles the player pause, a <see cref="PauseService"/> owner "Player pause".
///  * Play button: while running it cycles 1x -> 2x -> 3x -> 1x; while player-paused it resumes at the shown speed.
///  * F1 / F2 / F3 set 1x / 2x / 3x (and resume), Tab cycles, H opens the Info / how-to-play overlay.
///  * Every run starts at 1x. Keys do nothing while a menu, confirm, crisis prompt or the end screen is up.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-800)]
public class LPSpeedControl : MonoBehaviour
{
    public static LPSpeedControl Instance { get; private set; }

    /// <summary>Raised after the speed or the player pause changed.</summary>
    public static event Action Changed;

    /// <summary>
    /// Optional: the on-screen element that shows the pause (the top board's Pause button). The PauseService watchdog
    /// asks whether the pause is visible; without an indicator the pause trusts itself.
    /// </summary>
    public static RectTransform Indicator;

    private int speed = 1;
    private bool playerPaused;
    private bool applyPending;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
        Changed = null;
        Indicator = null;
    }

    // ------------------------------------------------------------------------------------------------ static API

    /// <summary>Selected speed (1, 2 or 3). Applies whenever no pause is held.</summary>
    public static int Speed => Instance != null ? Instance.speed : 1;

    /// <summary>True while the player holds the pause (Pause button / Space).</summary>
    public static bool IsPlayerPaused => Instance != null && Instance.playerPaused && PauseService.IsHeldBy(Instance);

    public static void TogglePause() { if (Instance != null) Instance.SetPausedInternal(!IsPlayerPaused); }

    public static void SetPaused(bool paused) { if (Instance != null) Instance.SetPausedInternal(paused); }

    /// <summary>Sets 1x / 2x / 3x. While the player pause holds, this also resumes.</summary>
    public static void SetSpeed(int value) { if (Instance != null) Instance.SetSpeedInternal(value); }

    public static void CycleSpeed() => SetSpeed(Speed >= 3 ? 1 : Speed + 1);

    /// <summary>Play button: resume at the shown speed when player-paused, otherwise cycle the speed.</summary>
    public static void PressPlay()
    {
        if (Instance == null) return;
        if (IsPlayerPaused) Instance.SetPausedInternal(false);
        else CycleSpeed();
    }

    // ------------------------------------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
        speed = 1;
        PauseService.SetSpeed(1f); // a 3x run must never carry into a restart
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        if (PauseService.IsHeldBy(this)) PauseService.Release(this);
    }

    private void Update()
    {
        HandleKeys();

        // The watchdog (or a scene reload / ReleaseAll) may have dropped our pause without telling us.
        if (playerPaused && !PauseService.IsHeldBy(this))
        {
            playerPaused = false;
            RaiseChanged();
        }
        ApplySpeedIfFree();
    }

    private void SetPausedInternal(bool paused)
    {
        if (paused == IsPlayerPaused) return;
        if (paused)
        {
            playerPaused = true;
            PauseService.Acquire(this, "Player pause", IsIndicatorVisible, OnForcedRelease);
        }
        else
        {
            playerPaused = false;
            PauseService.Release(this);
            applyPending = true;
            ApplySpeedIfFree();
        }
        RaiseChanged();
    }

    private void SetSpeedInternal(int value)
    {
        speed = Mathf.Clamp(value, 1, 3);
        applyPending = true;
        if (IsPlayerPaused) SetPausedInternal(false);
        ApplySpeedIfFree();
        RaiseChanged();
    }

    private void ApplySpeedIfFree()
    {
        if (!applyPending) return;
        PauseService.SetSpeed(speed); // while paused this only sets the speed the game resumes at
        applyPending = false;
    }

    private bool IsIndicatorVisible()
    {
        if (this == null || !isActiveAndEnabled) return false;
        return Indicator == null || Indicator.gameObject.activeInHierarchy;
    }

    private void OnForcedRelease()
    {
        playerPaused = false;
        RaiseChanged();
    }

    private static void RaiseChanged() => LPEvents.Each(Changed, h => h());

    // ------------------------------------------------------------------------------------------------ keys

    /// <summary>True when HUD hotkeys must not act (menus, confirm, crisis prompt, end screen, text input).</summary>
    public static bool KeysBlocked
    {
        get
        {
            if (InputGate.BlockingModalOpen || InputGate.MenuOpen) return true;
            if (LPConfirm.IsOpen || LPCrisis.IsOpen || LPUI.EndScreenShowing) return true;
            return TextFieldFocused();
        }
    }

    private void HandleKeys()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.ctrlKey.isPressed || kb.altKey.isPressed || kb.leftMetaKey.isPressed || kb.rightMetaKey.isPressed) return;
        if (!AnyHudKeyPressed(kb)) return;
        if (KeysBlocked) return;

        if (kb.spaceKey.wasPressedThisFrame) TogglePause();
        if (kb.f1Key.wasPressedThisFrame) SetSpeed(1);
        if (kb.f2Key.wasPressedThisFrame) SetSpeed(2);
        if (kb.f3Key.wasPressedThisFrame) SetSpeed(3);
        if (kb.tabKey.wasPressedThisFrame) CycleSpeed();
        Key help = GameKeys.Help;
        if (help != Key.None && kb[help].wasPressedThisFrame) LPUI.OpenInfo();
    }

    private static bool AnyHudKeyPressed(Keyboard kb)
    {
        if (kb.spaceKey.wasPressedThisFrame || kb.f1Key.wasPressedThisFrame || kb.f2Key.wasPressedThisFrame ||
            kb.f3Key.wasPressedThisFrame || kb.tabKey.wasPressedThisFrame) return true;
        Key help = GameKeys.Help;
        return help != Key.None && kb[help].wasPressedThisFrame;
    }

    private static bool TextFieldFocused()
    {
        var es = EventSystem.current;
        var go = es != null ? es.currentSelectedGameObject : null;
        if (go == null) return false;
        var f = go.GetComponent<TMP_InputField>();
        return f != null && f.isFocused;
    }
}
