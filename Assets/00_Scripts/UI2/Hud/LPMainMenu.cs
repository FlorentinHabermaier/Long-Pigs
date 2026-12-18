using TMPro;
using UnityEngine;

/// <summary>
/// Main menu (plan 1.9), module "MainMenu" on layer Menu. Shown at boot unless <see cref="LPGameFlow.SkipMainMenuOnce"/>
/// ("Try again": the flag is reset and a run without tutorial starts at once). Wood_only full screen + Bolts,
/// "LONG PIGS", "Manager #N reporting for duty", Butch (Cool), NEW GAME / TUTORIAL: ON|OFF / SETTINGS / QUIT. Holds the
/// pause and InputGate.MenuOpen while visible and blocks Esc (nothing to go back to) unless the settings screen is open
/// above it. It stays the lowest menu (settings / confirm opened from here draw above it).
/// </summary>
[DisallowMultipleComponent]
public class LPMainMenu : MonoBehaviour
{
    public const string PrefTutorialSeen = "LongPigs.TutorialSeen";

    public static LPMainMenu Instance { get; private set; }

    /// <summary>True while the main menu is on screen (including its fade-out).</summary>
    public static bool IsShowing => Instance != null && Instance.visible;

    [SerializeField] private GameObject content;
    [SerializeField] private CanvasGroup group;
    [SerializeField] private RectTransform frame;
    [SerializeField] private TextMeshProUGUI subLine;
    [SerializeField] private LPButton newGame, tutorialButton, settings, quit;

    private LPRestPose frameRest;
    private bool visible;
    private bool tutorial;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    // ============================================================================================ lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Wire();
    }

    private void Wire()
    {
        frameRest = LPRestPose.Of(frame);
        tutorial = PlayerPrefs.GetInt(PrefTutorialSeen, 0) == 0;
        newGame.OnClick = OnNewGame;
        tutorialButton.OnClick = OnToggleTutorial;
        settings.OnClick = LPUI.OpenSettings;
        quit.OnClick = LPGameFlow.QuitGame;
        LPUIRoot.AddBackBlocker(this, () => visible && !LPSettingsMenu.IsOpen && !LPConfirm.IsOpen);
        RefreshLabels();
    }

    /// <summary>After every manager's Awake (so RunFlow listens): show the menu, or start the run at once after "Try again".</summary>
    private void Start()
    {
        if (LPGameFlow.SkipMainMenuOnce)
        {
            LPGameFlow.SkipMainMenuOnce = false;
            LPGameFlow.StartRun(false);
            return;
        }
        if (LPGameFlow.RunStarted) return;
        Show();
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        LPUIRoot.RemoveBackBlocker(this);
        LPMenu.Release(this);
    }

    private void RefreshLabels()
    {
        int manager = RunTracker.Instance != null ? RunTracker.Instance.ManagerNumber : RunTracker.PersistentManagerNumber;
        subLine.text = "Manager #" + Mathf.Max(1, manager) + " reporting for duty";
        tutorialButton.Label.text = tutorial ? "TUTORIAL: ON" : "TUTORIAL: OFF";
    }

    // ============================================================================================ show / hide

    public void Show()
    {
        if (visible) return;
        visible = true;
        RefreshLabels();
        content.SetActive(true);
        transform.SetAsFirstSibling(); // settings / confirm opened from here draw above it
        LPMenu.Hold(this, "Main menu", () => this != null && visible && content.activeInHierarchy);
        LPMenu.PopIn(group);
    }

    /// <summary>Hides with a short fade (the run is already running behind it).</summary>
    public void Hide()
    {
        if (!visible) return;
        visible = false;
        LPMenu.Release(this);
        if (LPSettingsMenu.IsOpen) LPSettingsMenu.Instance.Hide();
        group.blocksRaycasts = false;
        group.interactable = false;
        LPAnim.Fade(group, 0f, 0.3f, () => { if (content != null && !visible) content.SetActive(false); });
    }

    private void LateUpdate()
    {
        if (visible) LPMenu.FitFrame(frame, frameRest);
    }

    // ============================================================================================ buttons

    private void OnNewGame()
    {
        if (!visible) return;
        LPGameFlow.TutorialEnabled = tutorial;
        Hide();
        LPGameFlow.StartRun(tutorial);
    }

    private void OnToggleTutorial()
    {
        tutorial = !tutorial;
        LPGameFlow.TutorialEnabled = tutorial;
        RefreshLabels();
    }
}
