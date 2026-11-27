using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Player pause and game speed (ui-spec 7.1 group 6 and 7.2).
///
///  * Space pauses / resumes, F1 / F2 / F3 set 1x / 2x / 3x, Tab cycles the speed. Buttons in the status bar do the
///    same (icon + hotkey badge + tooltip). Choosing a speed while player-paused resumes at that speed.
///  * The player pause is a <see cref="PauseService"/> owner like the modals ("Player pause"), so the watchdog can tell
///    it apart from a leak and a crisis memo never resumes the game behind the player's back. Its visibility predicate
///    is the PAUSED chip itself.
///  * Any pause is visible: a PAUSED chip under the status bar names the owner ("Paused", "Paused - incident memo",
///    "Paused - review"), a 4 px warn frame surrounds the world, and <see cref="IsGamePaused"/> lets timers show a pause
///    glyph. A pause the watchdog had to break is logged as an alert ("Pause released").
///  * Planning stays allowed while the player pause is on (building, belts, selection): only modals block input.
///  * Default 1x on every run start.
/// </summary>
[DefaultExecutionOrder(-800)]
public class GameSpeedUI : MonoBehaviour
{
    public static GameSpeedUI Instance { get; private set; }

    /// <summary>Raised after the speed or the player pause changed.</summary>
    public static event Action Changed;

    public static readonly int[] Speeds = { 1, 2, 3 };

    private int speed = 1;
    private bool playerPaused;
    private bool applyPending;

    private RectTransform group;
    private UIButton pauseButton, helpButton;
    private readonly UIButton[] speedButtons = new UIButton[3];
    private RectTransform chip;
    private Image chipBg;
    private TextMeshProUGUI chipText;
    private Image chipIcon;
    private readonly Image[] frame = new Image[4];
    private string lastChip;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
        Changed = null;
    }

    // ------------------------------------------------------------------ public API

    /// <summary>Selected speed (1, 2 or 3). Applies whenever no pause is held.</summary>
    public int Speed => speed;

    /// <summary>True while the player holds the pause (Space).</summary>
    public bool IsPlayerPaused => playerPaused && PauseService.IsHeldBy(this);

    /// <summary>True while the game is frozen for any reason (player, modal, or a raw timeScale 0).</summary>
    public static bool IsGamePaused => PauseService.IsPaused || Time.timeScale <= 0f;

    public void TogglePause() => SetPaused(!IsPlayerPaused);

    public void SetPaused(bool paused)
    {
        if (paused == IsPlayerPaused) return;
        if (paused)
        {
            playerPaused = true;
            PauseService.Acquire(this, "Player pause", IsChipVisible, OnForcedRelease);
        }
        else
        {
            playerPaused = false;
            PauseService.Release(this);
            applyPending = true;
            ApplySpeedIfFree();
        }
        Refresh();
        RaiseChanged();
    }

    /// <summary>Sets 1x / 2x / 3x. While only the player pause holds, this also resumes.</summary>
    public void SetSpeed(int value)
    {
        speed = Mathf.Clamp(value, 1, 3);
        applyPending = true;
        if (IsPlayerPaused) SetPaused(false);
        ApplySpeedIfFree();
        Refresh();
        RaiseChanged();
    }

    public void CycleSpeed() => SetSpeed(speed >= 3 ? 1 : speed + 1);

    /// <summary>Owner word for the PAUSED chip, or null when the game runs.</summary>
    public string PauseOwnerText()
    {
        if (!IsGamePaused) return null;
        if (IsPlayerPaused) return "PAUSED";
        if (CrisisUI.IsOpen) return "PAUSED - incident memo";
        EndScreenUI end = EndScreenUI.Instance;
        if (end != null && end.IsShowing) return "PAUSED - review";
        return "PAUSED";
    }

    // ------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
        speed = 1;
        // A run always starts at 1x (a 3x run must not carry into the restart).
        PauseService.SetSpeed(1f);
        Build();
        Refresh();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (PauseService.IsHeldBy(this)) PauseService.Release(this);
        if (group != null) Destroy(group.gameObject);
        if (chip != null) Destroy(chip.gameObject);
        for (int i = 0; i < frame.Length; i++) if (frame[i] != null) Destroy(frame[i].gameObject);
    }

    private void Update()
    {
        HandleKeys();

        // The watchdog (or a scene reload) may have dropped our pause without telling us.
        if (playerPaused && !PauseService.IsHeldBy(this))
        {
            playerPaused = false;
            Refresh();
            RaiseChanged();
        }

        ApplySpeedIfFree();
        RefreshPausedState();
    }

    private void ApplySpeedIfFree()
    {
        if (!applyPending) return;
        PauseService.SetSpeed(speed); // while paused this only sets the speed the game resumes at
        applyPending = false;
    }

    private bool IsChipVisible() => this != null && isActiveAndEnabled && chip != null && chip.gameObject.activeInHierarchy;

    private void OnForcedRelease()
    {
        playerPaused = false;
        AlertFeedUI.Post("Pause released (no visible owner)", UIStatus.Paused);
        Refresh();
        RaiseChanged();
    }

    private static void RaiseChanged()
    {
        try { Changed?.Invoke(); } catch (Exception e) { Debug.LogException(e); }
    }

    // ------------------------------------------------------------------ keys

    private void HandleKeys()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        if (InputGate.BlockingModalOpen) return;    // crisis memo / end screen own Space and Enter
        if (kb.ctrlKey.isPressed || kb.altKey.isPressed || kb.leftMetaKey.isPressed || kb.rightMetaKey.isPressed) return;
        if (TextFieldFocused()) return;

        // Pause menu up: Space resumes (closes it); it must not unpause the farm behind the open menu.
        if (InputGate.MenuOpen)
        {
            if (kb.spaceKey.wasPressedThisFrame) PauseMenuUI.Ensure().Close();
            return;
        }
        if (kb.spaceKey.wasPressedThisFrame) Press(pauseButton, TogglePause);
        if (kb.f1Key.wasPressedThisFrame) Press(speedButtons[0], () => SetSpeed(1));
        if (kb.f2Key.wasPressedThisFrame) Press(speedButtons[1], () => SetSpeed(2));
        if (kb.f3Key.wasPressedThisFrame) Press(speedButtons[2], () => SetSpeed(3));
        if (kb.tabKey.wasPressedThisFrame) CycleSpeed();
    }

    private static void Press(UIButton b, Action fallback)
    {
        if (b != null && b.isActiveAndEnabled) b.Press();
        else fallback();
    }

    private static bool TextFieldFocused()
    {
        var es = EventSystem.current;
        var go = es != null ? es.currentSelectedGameObject : null;
        if (go == null) return false;
        var f = go.GetComponent<TMP_InputField>();
        return f != null && f.isFocused;
    }

    // ------------------------------------------------------------------ visuals

    private void Refresh()
    {
        bool paused = IsPlayerPaused;
        if (pauseButton != null)
        {
            pauseButton.SetIcon(paused ? UIIcon.Play : UIIcon.Pause);
            pauseButton.SetFill(paused ? UITheme.Warn : (Color?)null);
            pauseButton.Tip.Title = paused ? "Resume" : "Pause";
            pauseButton.Tip.Body = paused
                ? "The farm is paused. You can still build, lay belts and select."
                : "Pause the farm. Building, belts and selection keep working while paused.";
        }
        for (int i = 0; i < speedButtons.Length; i++)
            if (speedButtons[i] != null) speedButtons[i].SetSelected(!paused && speed == Speeds[i]);
    }

    private void RefreshPausedState()
    {
        string owner = PauseOwnerText();
        bool on = owner != null;
        if (chip != null)
        {
            if (chip.gameObject.activeSelf != on) chip.gameObject.SetActive(on);
            if (on && owner != lastChip)
            {
                lastChip = owner;
                chipText.text = owner;
                float w = chipText.GetPreferredValues(owner).x + 24f + 20f + 24f;
                chip.sizeDelta = new Vector2(Mathf.Max(200f, w), 36f);
            }
        }
        // The crisis memo / end screen draw their own frame; ours covers the HUD-level pause.
        for (int i = 0; i < frame.Length; i++)
            if (frame[i] != null && frame[i].gameObject.activeSelf != on) frame[i].gameObject.SetActive(on);
        if (on && chipBg != null)
        {
            float pulse = 0.85f + 0.15f * Mathf.Sin(Time.unscaledTime * 3f);
            chipBg.color = UITheme.WithAlpha(UITheme.Warn, pulse);
        }
    }

    private void Build()
    {
        RectTransform hud = UIRoot.Layer(UILayer.HUD);

        // ---- time controls: top right, inside the 64 px status bar
        group = UITheme.Rect(hud, "TimeControls");
        UITheme.Place(group, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-16f, -12f), new Vector2(224f, 40f));
        UITheme.HStack(group, 6f, null, TextAnchor.MiddleRight);

        pauseButton = UITheme.IconButton(group, UIIcon.Pause, TogglePause, "Pause", "Space");
        for (int i = 0; i < 3; i++)
        {
            int s = Speeds[i];
            var b = UITheme.Button(group, s + "x", () => SetSpeed(s), UIIcon.None, null, UIButtonStyle.Secondary,
                new Vector2(40f, 40f), null);
            b.Label.fontStyle = FontStyles.Bold;
            var hl = b.Label.transform.parent.GetComponent<HorizontalLayoutGroup>();
            if (hl != null) hl.padding = new RectOffset(2, 2, 0, 0);   // "3x" fits a 40 px square
            b.Hotkey = "F" + (i + 1);
            b.Tip.Title = "Speed " + s + "x";
            b.Tip.Body = s == 1 ? "Normal speed." : s == 2 ? "Double speed. Deadlines run twice as fast too." : "Triple speed. Corporate loves throughput.";
            b.Tip.Hotkey = "F" + (i + 1) + " / Tab";
            b.Tip.enabled = true;
            speedButtons[i] = b;
        }
        helpButton = UITheme.IconButton(group, UIIcon.Info, HelpOverlayUI.Toggle, "Help: keys, icons, flow", "H");
        helpButton.Tip.Body = "Opens the help: every key, the status icons and the Pen > Butcher > Plant > Dock flow.\n" +
                              "Space pause  ·  F1/F2/F3 speed (" + GameKeys.MacFnNote + ")  ·  Esc back";
        HelpOverlayUI.Ensure();
        helpButton.Style = UIButtonStyle.Ghost;
        UIRoot.Reserve(group);

        // ---- PAUSED chip (bottom centre); click resumes when the player owns the pause
        chipBg = UITheme.Box(hud, "PausedChip", UITheme.Warn, 18, true);
        chip = chipBg.rectTransform;
        // Bottom centre, between Marbles (bottom left) and the inspector (bottom right): the top centre belongs to the
        // tutorial / memo notes, which the chip used to cover.
        UITheme.Place(chip, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(200f, 36f));
        var content = UITheme.Rect(chip, "Content");
        UITheme.Stretch(content);
        UITheme.HStack(content, 8f, new RectOffset(12, 12, 0, 0), TextAnchor.MiddleCenter);
        chipIcon = UITheme.Icon(content, UIIcon.Pause, 20f, UITheme.BrandInk);
        chipText = UITheme.Label(content, "PAUSED", UITheme.SizeBody, UITheme.BrandInk, true, TextAlignmentOptions.Center, "Word");
        UITheme.Layout(chipText, -1f, 36f);
        var fit = chipText.gameObject.AddComponent<ContentSizeFitter>();
        fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        var relay = chip.gameObject.AddComponent<UIPointerRelay>();
        relay.Click = () => { if (IsPlayerPaused) SetPaused(false); };
        UITheme.Tooltip(chip.gameObject, "Paused", () => IsPlayerPaused
            ? "You paused the farm. Click or press Space to resume."
            : CrisisUI.IsOpen ? "An incident memo is waiting for a decision." : "The farm is paused.", "Space");
        chip.gameObject.SetActive(false);

        // ---- 4 px warn frame around the world while paused (never blocks clicks)
        for (int i = 0; i < 4; i++)
        {
            var rt = UITheme.Rect(hud, "PausedFrame" + i);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = UITheme.WithAlpha(UITheme.Warn, 0.4f);
            img.raycastTarget = false;
            switch (i)
            {
                case 0: rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(0.5f, 1f); rt.sizeDelta = new Vector2(0f, 4f); rt.anchoredPosition = new Vector2(0f, -64f); break;
                case 1: rt.anchorMin = new Vector2(0f, 0f); rt.anchorMax = new Vector2(1f, 0f); rt.pivot = new Vector2(0.5f, 0f); rt.sizeDelta = new Vector2(0f, 4f); break;
                case 2: rt.anchorMin = new Vector2(0f, 0f); rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 0.5f); rt.offsetMin = new Vector2(0f, 0f); rt.offsetMax = new Vector2(4f, -64f); break;
                default: rt.anchorMin = new Vector2(1f, 0f); rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(1f, 0.5f); rt.offsetMin = new Vector2(-4f, 0f); rt.offsetMax = new Vector2(0f, -64f); break;
            }
            rt.gameObject.SetActive(false);
            frame[i] = img;
        }
    }
}
