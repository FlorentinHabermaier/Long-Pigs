using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Pause menu (fix round 2, Nielsen "user control and freedom"): Esc with nothing else open (UIBack step 6) opens it.
/// Resume, Help, Settings (master volume, UI scale 90-125 %, letter-key rebinding from <see cref="GameKeys"/>),
/// Restart run (asks first) and Quit (asks first). It takes the player pause (the PAUSED chip names it) and gives it
/// back on close. It lives on the Modal layer but is NOT a blocking modal: the HUD stays readable and undimmed behind
/// it; <see cref="InputGate.MenuOpen"/> keeps gameplay hotkeys and world clicks from acting behind it.
/// Esc / right-click close it again through <see cref="UIBack"/> (one press = one step: confirm, settings, menu).
/// </summary>
[DefaultExecutionOrder(150)] // before UIRoot (200): a key-capture Esc must be consumed before the back stack sees it
public class PauseMenuUI : MonoBehaviour
{
    private static PauseMenuUI instance;

    public const string PrefVolume = "LongPigs.MasterVolume";
    public const string PrefUiScale = "LongPigs.UiScale";
    private const float W = 560f, H = 660f;

    private RectTransform backdrop, panel;
    private RectTransform mainPage, settingsPage, confirmBox;
    private TextMeshProUGUI confirmText, managerLine, keyNote;
    private UIButton confirmYes, skipTutorial;
    private System.Action confirmAction;
    private UIStepper volume, uiScale;
    private readonly System.Collections.Generic.List<KeyRow> keyRows = new System.Collections.Generic.List<KeyRow>();
    private KeyRow capturing;
    private bool heldPlayerPause, wasPlayerPaused;

    private class KeyRow
    {
        public GameKeys.Action Id;
        public UIButton Button;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => instance = null;

    /// <summary>Applies the stored volume and UI scale at the start of every run.</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void ApplyStoredSettings()
    {
        ApplyVolume(StoredVolume);
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        ApplyUiScale(StoredUiScale);
    }

    private static void OnSceneLoaded(Scene s, LoadSceneMode m)
    {
        InputGate.MenuOpen = false;
        ApplyVolume(StoredVolume);
        ApplyUiScale(StoredUiScale);
    }

    public static bool IsOpen => instance != null && instance.panel != null && instance.panel.gameObject.activeSelf;

    public static PauseMenuUI Ensure()
    {
        if (instance != null) return instance;
        instance = FindAnyObjectByType<PauseMenuUI>();
        if (instance == null) instance = new GameObject("PauseMenuUI").AddComponent<PauseMenuUI>();
        return instance;
    }

    /// <summary>Esc with nothing open (UIRoot back routing).</summary>
    public static void OpenMenu()
    {
        if (InputGate.BlockingModalOpen) return;
        Ensure().Open();
    }

    private void Awake()
    {
        if (instance != null && instance != this) { Destroy(this); return; }
        instance = this;
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
        UIBack.Remove(this);
        UIBack.Remove(confirmBox);
        UIBack.Remove(settingsPage);
        InputGate.MenuOpen = false;
        InputGate.Pop(this);
        ReleasePause();
        if (backdrop != null) Destroy(backdrop.gameObject);
        if (panel != null) Destroy(panel.gameObject);
    }

    // ------------------------------------------------------------------ open / close

    public void Open()
    {
        if (panel == null) Build();
        backdrop.gameObject.SetActive(true);
        panel.gameObject.SetActive(true);
        backdrop.SetAsLastSibling();
        panel.SetAsLastSibling();
        ShowPage(false);
        HideConfirm();
        InputGate.MenuOpen = true;
        TakePause();
        int manager = RunTracker.Instance != null ? RunTracker.Instance.ManagerNumber : RunTracker.PersistentManagerNumber;
        managerLine.text = "Manager #" + manager + "  ·  " + GameKeys.RulesLine;
        RefreshTutorialButtons();
        UIBack.Push(this, () => { if (!IsOpen) return false; Close(); return true; });
    }

    public void Close()
    {
        StopCapture();
        HideConfirm();
        UIBack.Remove(settingsPage);
        UIBack.Remove(this);
        if (panel != null) panel.gameObject.SetActive(false);
        if (backdrop != null) backdrop.gameObject.SetActive(false);
        InputGate.MenuOpen = false;
        ReleasePause();
    }

    private void TakePause()
    {
        GameSpeedUI gs = GameSpeedUI.Instance;
        if (gs != null)
        {
            wasPlayerPaused = gs.IsPlayerPaused;
            if (!wasPlayerPaused) gs.SetPaused(true);
            heldPlayerPause = true;
            return;
        }
        // No speed controls in this scene: hold the pause ourselves (visible while the menu is up).
        PauseService.Acquire(this, "Pause menu", () => IsOpen, () => { if (IsOpen) Close(); });
        heldPlayerPause = false;
    }

    private void ReleasePause()
    {
        if (PauseService.IsHeldBy(this)) PauseService.Release(this);
        if (!heldPlayerPause) return;
        heldPlayerPause = false;
        GameSpeedUI gs = GameSpeedUI.Instance;
        if (gs != null && !wasPlayerPaused) gs.SetPaused(false);
    }

    // ------------------------------------------------------------------ update

    private void Update()
    {
        if (!IsOpen) return;
        if (InputGate.BlockingModalOpen && capturing == null) { Close(); return; } // crisis memo / end screen take over
        if (capturing != null) PollCapture();
    }

    private void PollCapture()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null) return;
        if (kb.escapeKey.wasPressedThisFrame)
        {
            UIBack.ConsumeThisFrame(); // Esc cancels the capture only, it must not close the menu too
            StopCapture();
            return;
        }
        for (Key k = Key.A; k <= Key.Z; k++)
        {
            if (!kb[k].wasPressedThisFrame) continue;
            KeyRow row = capturing;
            if (GameKeys.TryRebind(row.Id, k, out string why))
            {
                StopCapture();
                RefreshKeys();
                keyNote.text = GameKeys.Name(k) + " now: " + LabelOf(row.Id) + ". Panel key badges update after a restart.";
            }
            else
            {
                row.Button.Fail(why);
            }
            return;
        }
    }

    private void StartCapture(KeyRow row)
    {
        StopCapture();
        capturing = row;
        row.Button.SetText("Press a letter...");
        row.Button.SetSelected(true);
        // While capturing, the letter must not also reach the farm (B would buy, G would process).
        InputGate.Push(this);
    }

    private void StopCapture()
    {
        if (capturing == null) return;
        capturing.Button.SetSelected(false);
        capturing = null;
        InputGate.Pop(this);
        RefreshKeys();
    }

    // ------------------------------------------------------------------ actions

    private void OnHelp()
    {
        HelpOverlayUI.Ensure().Open(); // on top of the menu; Esc closes the help first
    }

    private void OnRestart()
    {
        Confirm("Restart this run?\nThe farm resets. Corporate files a walk-out as a termination: the next manager takes over.",
            "Restart run", Restart);
    }

    private void OnReplayTutorial()
    {
        Confirm("Replay the tutorial?\nThe run restarts and Marbles walks you through it again. Corporate files the walk-out as a termination.",
            "Replay tutorial", () => { TutorialDirector.ResetSeen(); Restart(); });
    }

    private void OnSkipTutorial()
    {
        TutorialDirector.Instance?.SkipTutorial();
        RefreshTutorialButtons();
        Close();
    }

    private void RefreshTutorialButtons()
    {
        if (skipTutorial == null) return;
        TutorialDirector td = TutorialDirector.Instance;
        skipTutorial.gameObject.SetActive(td != null && td.CanSkip);
    }

    private void OnQuit()
    {
        Confirm("Quit to the desktop?\nThe run is lost and counts as a termination.", "Quit", Quit);
    }

    private static void Restart()
    {
        InputGate.MenuOpen = false;
        PauseService.ReleaseAll("restart");
        PauseService.SetSpeed(1f);
        Scene scene = SceneManager.GetActiveScene();
        if (scene.buildIndex >= 0) { SceneManager.LoadScene(scene.buildIndex); return; }
#if UNITY_EDITOR
        UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
        SceneManager.LoadScene(scene.name);
#endif
    }

    private static void Quit()
    {
        PlayerPrefs.Save();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void Confirm(string text, string yesLabel, System.Action onYes)
    {
        confirmText.text = text;
        confirmYes.SetText(yesLabel);
        confirmAction = onYes;
        confirmBox.gameObject.SetActive(true);
        UIBack.Push(confirmBox, () => { if (!confirmBox.gameObject.activeSelf) return false; HideConfirm(); return true; });
    }

    private void HideConfirm()
    {
        if (confirmBox == null) return;
        confirmBox.gameObject.SetActive(false);
        confirmAction = null;
        UIBack.Remove(confirmBox);
    }

    private void ShowPage(bool settings)
    {
        if (mainPage == null) return;
        StopCapture();
        mainPage.gameObject.SetActive(!settings);
        settingsPage.gameObject.SetActive(settings);
        if (settings)
        {
            HideConfirm();
            volume.SetValue(Mathf.Round(StoredVolume * 100f), false);
            uiScale.SetValue(StoredUiScale, false);
            RefreshKeys();
            keyNote.text = "Click a key, then press a letter. A key already in use swaps places. W A S D stay with the camera.";
            UIBack.Push(settingsPage, () => { if (!settingsPage.gameObject.activeSelf) return false; ShowPage(false); return true; });
        }
        else UIBack.Remove(settingsPage);
    }

    private void RefreshKeys()
    {
        foreach (KeyRow r in keyRows)
        {
            if (r == capturing) continue;
            Key k = GameKeys.Get(r.Id);
            bool isDefault = k == GameKeys.DefaultOf(r.Id);
            r.Button.SetText(GameKeys.Name(k) + (isDefault ? "" : " *"));
        }
    }

    private static string LabelOf(GameKeys.Action a)
    {
        foreach (var r in GameKeys.RebindableKeys) if (r.Id == a) return r.Label;
        return a.ToString();
    }

    // ------------------------------------------------------------------ settings

    public static float StoredVolume
    {
        get { try { return Mathf.Clamp01(PlayerPrefs.GetFloat(PrefVolume, 1f)); } catch { return 1f; } }
    }

    /// <summary>UI scale in percent (90 - 125).</summary>
    public static float StoredUiScale
    {
        get
        {
            // No saved choice yet: small screens (e.g. 1280x720) start at 115 % so the smallest text stays readable.
            float fallback = Screen.height > 0 && Screen.height < 900 ? 115f : 100f;
            try
            {
                if (!PlayerPrefs.HasKey(PrefUiScale)) return fallback;
                return Mathf.Clamp(PlayerPrefs.GetFloat(PrefUiScale, 100f), 90f, 125f);
            }
            catch { return fallback; }
        }
    }

    private static void ApplyVolume(float v) => AudioListener.volume = Mathf.Clamp01(v);

    /// <summary>Scales the one canvas: a smaller reference resolution = bigger UI.</summary>
    private static void ApplyUiScale(float percent)
    {
        UIRoot root = UIRoot.Instance;
        if (root == null || root.Scaler == null) return;
        float k = Mathf.Clamp(percent, 90f, 125f) / 100f;
        root.Scaler.referenceResolution = UIRoot.ReferenceResolution / k;
    }

    private void OnVolume(float v)
    {
        float vol = Mathf.Clamp01(v / 100f);
        ApplyVolume(vol);
        try { PlayerPrefs.SetFloat(PrefVolume, vol); PlayerPrefs.Save(); } catch { }
    }

    private void OnUiScale(float v)
    {
        float p = Mathf.Clamp(Mathf.Round(v / 5f) * 5f, 90f, 125f);
        ApplyUiScale(p);
        try { PlayerPrefs.SetFloat(PrefUiScale, p); PlayerPrefs.Save(); } catch { }
    }

    // ------------------------------------------------------------------ build

    private void Build()
    {
        RectTransform layer = UIRoot.Layer(UILayer.Modal);

        // A light veil: the HUD stays readable, but clicks never fall through into the world.
        var veil = UITheme.Box(layer, "PauseVeil", new Color(0f, 0f, 0f, 0.28f), 0, true, false);
        backdrop = veil.rectTransform;
        UITheme.Stretch(backdrop);
        var veilClick = veil.gameObject.AddComponent<UIPointerRelay>();
        veilClick.Click = () => { if (capturing == null && !HelpOverlayUI.IsOpen) Close(); };

        var bg = UITheme.Panel(layer, "PauseMenu", UIPanelStyle.Dark);
        panel = bg.rectTransform;
        UITheme.Place(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(W, H));
        UITheme.Header(panel, "Paused", "Sunny Acres Provisions  ·  the farm waits for you", UIIcon.Pause, Close);

        var body = UITheme.Rect(panel, "Body");
        UITheme.Stretch(body, 20f, UITheme.HeaderHeight + 12f, 20f, 20f);

        // ---- main page
        mainPage = UITheme.Rect(body, "Main");
        UITheme.Stretch(mainPage);
        UITheme.VStack(mainPage, 10f);
        managerLine = UITheme.Label(mainPage, "", UITheme.SizeSmall, UITheme.TextDim, false, TextAlignmentOptions.MidlineLeft, "Manager", true);
        UITheme.Layout(managerLine, -1f, 44f);
        UITheme.Button(mainPage, "Resume", Close, UIIcon.Play, "Esc", UIButtonStyle.Primary, null, "Back to the farm.");
        UITheme.Button(mainPage, "Help and keys", OnHelp, UIIcon.Info, GameKeys.Name(GameKeys.Action.Help), UIButtonStyle.Secondary, null,
            "How the farm works, every key, the status icons.");
        UITheme.Button(mainPage, "Settings", () => ShowPage(true), UIIcon.Gear, null, UIButtonStyle.Secondary, null,
            "Volume, UI scale, key bindings.");
        var gap = UITheme.Rect(mainPage, "Gap");
        UITheme.Layout(gap, -1f, 12f);
        var restart = UITheme.Button(mainPage, "Restart run", OnRestart, UIIcon.ArrowRight, null, UIButtonStyle.Danger, null,
            "Start over with a fresh farm. Asks first.");
        var quit = UITheme.Button(mainPage, "Quit to desktop", OnQuit, UIIcon.Power, null, UIButtonStyle.Danger, null, "Asks first.");

        // tutorial row: replay (restarts the run, asks first) / skip (only while the walkthrough runs)
        var tutRow = UITheme.Rect(mainPage, "Tutorial");
        UITheme.HStack(tutRow, 8f);
        UITheme.Layout(tutRow, -1f, UITheme.SecondaryHeight);
        UITheme.Button(tutRow, "Replay tutorial", OnReplayTutorial, UIIcon.None, null, UIButtonStyle.Secondary, null,
            "Restart the run with Marbles' full walkthrough. Asks first.");
        skipTutorial = UITheme.Button(tutRow, "Skip tutorial", OnSkipTutorial, UIIcon.None, null, UIButtonStyle.Ghost, null,
            "End the walkthrough now. Replay it any time from here.");

        // confirm box (inside the main page, below the buttons)
        var cb = UITheme.Panel(mainPage, "Confirm", UIPanelStyle.Raised);
        confirmBox = cb.rectTransform;
        UITheme.VStack(confirmBox, 8f, new RectOffset(14, 14, 12, 12));
        UITheme.Layout(cb, -1f, 150f);
        confirmText = UITheme.Label(confirmBox, "", UITheme.SizeBody, UITheme.Text, false, TextAlignmentOptions.TopLeft, "Text", true);
        UITheme.Layout(confirmText, -1f, 72f);
        var row = UITheme.Rect(confirmBox, "Buttons");
        UITheme.HStack(row, 8f, null, TextAnchor.MiddleRight);
        UITheme.Layout(row, -1f, UITheme.SecondaryHeight);
        UITheme.Button(row, "Cancel", HideConfirm, UIIcon.None, "Esc", UIButtonStyle.Ghost);
        confirmYes = UITheme.Button(row, "Yes", () => { var a = confirmAction; HideConfirm(); a?.Invoke(); }, UIIcon.None, null, UIButtonStyle.Danger);
        confirmBox.gameObject.SetActive(false);
        _ = restart; _ = quit;

        // ---- settings page
        settingsPage = UITheme.Rect(body, "Settings");
        UITheme.Stretch(settingsPage);
        var scroll = UITheme.ScrollArea(settingsPage, out RectTransform content, 6f);
        UITheme.Stretch((RectTransform)scroll.transform, 0f, 0f, 0f, UITheme.SecondaryHeight + 10f);

        UITheme.SectionHeading(content, "Sound and display");
        volume = SettingRow(content, "Master volume", 0f, 100f, 10f, OnVolume, v => Mathf.RoundToInt(v) + " %");
        uiScale = SettingRow(content, "UI scale", 90f, 125f, 5f, OnUiScale, v => Mathf.RoundToInt(v) + " %");

        UITheme.SectionHeading(content, "Keys");
        keyNote = UITheme.Label(content, "", UITheme.SizeSmall, UITheme.TextDim, false, TextAlignmentOptions.TopLeft, "KeyNote", true);
        UITheme.Layout(keyNote, -1f, 44f);
        foreach (GameKeys.Rebindable r in GameKeys.RebindableKeys)
        {
            var kr = new KeyRow { Id = r.Id };
            var line = UITheme.Rect(content, "Key " + r.Id);
            UITheme.HStack(line, 8f);
            UITheme.Layout(line, -1f, 36f);
            var l = UITheme.Label(line, r.Label, UITheme.SizeSmall, UITheme.Text, false, TextAlignmentOptions.MidlineLeft, "Label");
            UITheme.Layout(l, -1f, 36f, 1f);
            KeyRow captured = kr;
            kr.Button = UITheme.Button(line, GameKeys.Name(r.Id), () => StartCapture(captured), UIIcon.None, null, UIButtonStyle.Secondary,
                new Vector2(150f, 34f), "Default: " + GameKeys.Name(r.Default));
            keyRows.Add(kr);
        }
        UITheme.Button(content, "Reset keys to default", () => { StopCapture(); GameKeys.ResetAll(); RefreshKeys(); keyNote.text = "Keys reset. Panel key badges update after a restart."; },
            UIIcon.None, null, UIButtonStyle.Ghost);

        var back = UITheme.Button(settingsPage, "Back", () => ShowPage(false), UIIcon.None, "Esc", UIButtonStyle.Secondary, new Vector2(140f, UITheme.SecondaryHeight));
        UITheme.Place(back.Rect, new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero, back.Rect.sizeDelta);
        settingsPage.gameObject.SetActive(false);

        backdrop.gameObject.SetActive(false);
        panel.gameObject.SetActive(false);
    }

    private static UIStepper SettingRow(Transform parent, string label, float min, float max, float step,
        System.Action<float> onChanged, System.Func<float, string> format)
    {
        var line = UITheme.Rect(parent, "Setting " + label);
        UITheme.HStack(line, 8f);
        UITheme.Layout(line, -1f, 40f);
        var l = UITheme.Label(line, label, UITheme.SizeBody, UITheme.Text, false, TextAlignmentOptions.MidlineLeft, "Label");
        UITheme.Layout(l, -1f, 40f, 1f);
        return UITheme.Stepper(line, min, min, max, step, onChanged, format);
    }
}
